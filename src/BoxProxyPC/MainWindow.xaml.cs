using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BoxProxyPC.Services;
using BoxProxyPC.Views;

namespace BoxProxyPC;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private bool _ready;
    private readonly Dictionary<string, FrameworkElement> _pageCache = new();

    private T GetPage<T>(string key) where T : FrameworkElement, IRefreshablePage, new()
    {
        if (_pageCache.TryGetValue(key, out var existing)) return (T)existing;
        var page = new T { Host = this, Visibility = Visibility.Collapsed };
        PageHost.Children.Add(page);
        _pageCache[key] = page;
        return page;
    }

    private IRefreshablePage GetPageForKey(string key)
    {
        return key switch
        {
            "overview" => PageOverview, "smart" => PageSmart, "nodes" => PageNodes, "subs" => PageSubs,
            "profiles" => PageProfiles, "rules" => PageRules, "conns" => PageConns, "logs" => PageLogs, "settings" => PageSettings, _ => null
        };
    }

    private OverviewPage PageOverview => GetPage<OverviewPage>("overview");
    private SmartPage PageSmart => GetPage<SmartPage>("smart");
    private NodesPage PageNodes => GetPage<NodesPage>("nodes");
    private SubscriptionsPage PageSubs => GetPage<SubscriptionsPage>("subs");
    private ProfilesPage PageProfiles => GetPage<ProfilesPage>("profiles");
    private RulesPage PageRules => GetPage<RulesPage>("rules");
    private ConnectionsPage PageConns => GetPage<ConnectionsPage>("conns");
    private LogsPage PageLogs => GetPage<LogsPage>("logs");
    private SettingsPage PageSettings => GetPage<SettingsPage>("settings");
    private SettingsPage ExistingSettings => _pageCache.TryGetValue("settings", out var p) ? p as SettingsPage : null;
    private string _current = "overview";
    private DispatcherTimer _timer;
    private DispatcherTimer _toastTimer;
    private int _tickCount;
    private bool _ticking;
    private bool _restarting;
    private CancellationTokenSource _trafficCts;
    private readonly List<long> _downHist = new();
    private readonly List<long> _upHist = new();
    private readonly object _histLock = new();

    public long LastDownSpeed { get; private set; }
    public long LastUpSpeed { get; private set; }
    public long TotalDown { get; private set; }
    public long TotalUp { get; private set; }
    public long LatestMemory { get; private set; }
    public int ActiveConnections { get; private set; }
    public int LatestRuleCount { get; private set; }
    public int LatestRuleProviderCount { get; private set; }
    public int LatestRuleSetCount { get; private set; }
    public int TrafficSequence { get; private set; }
    public bool TunEnabled { get; private set; }
    private bool _tunBusy;
    private bool apiReadyFirstScreen;
    private DateTime _lastGuardAt = DateTime.MinValue;
    private DateTime _lastGuardLogAt = DateTime.MinValue;
    private bool _guardBusy;
    public Dictionary<string, ProxyInfo> LatestProxies { get; private set; } = new();
    public ConnectionsSnapshot LatestConnections { get; private set; } = new();
    public string LatestMode { get; private set; } = "rule";
    public string LastStartupError { get; private set; } = "";

    public MainWindow()
    {
        InitializeComponent();
        try
        {
            var icon = new BitmapImage(new Uri(Path.Combine(AppPaths.BaseDir, "assets", "app.png")));
            Icon = icon;
            AppTitleBar.Icon = new Wpf.Ui.Controls.ImageIcon { Source = icon };
        }
        catch { }

        var tray = AppServices.Tray;
        tray.ShowRequested += () => Dispatcher.BeginInvoke(new Action(ShowFromTray));
        tray.ToggleProxyRequested += () => Dispatcher.BeginInvoke(new Action(async () => await SetSystemProxyAsync(!AppServices.SysProxy.IsEnabledByUs(), true)));
        tray.RestartRequested += () => Dispatcher.BeginInvoke(new Action(async () => await RestartKernelAsync(true)));
        tray.ExitRequested += () => Dispatcher.BeginInvoke(new Action(async () => await App.Instance.ExitAppAsync()));
        tray.LatencyTestRequested += () => Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (!AppServices.Kernel.IsRunning) { ShowToast("内核未运行，无法测速", 3000); return; }
            try
            {
                var res = await AppServices.Api.GetDelayAsync("智能选择", AppServices.Settings.Current.TestUrl, 5000, group: true);
                string msg = res.Ok ? $"Smart 组延迟：{res.Delay} ms" : "测速失败：" + (string.IsNullOrEmpty(res.Error) ? "超时" : res.Error);
                AppServices.Tray.ShowBalloon("BoxProxy Smart · 测速", msg);
                if (IsVisible) ShowToast(msg, 3500);
            }
            catch (Exception ex) { AppServices.Tray.ShowBalloon("BoxProxy Smart · 测速", "测速失败：" + ex.Message); }
        }));
        tray.QuickSwitchOptionsProvider = () => LatestProxies.TryGetValue("总模式", out var z) ? z.All.ToList() : new List<string>();
        tray.CurrentQuickSelectionProvider = () => LatestProxies.TryGetValue("总模式", out var z) ? z.Now : "";
        tray.QuickSwitchRequested += name => Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await AppServices.Api.SelectProxyAsync("总模式", name);
                AppLog.Write("托盘快速切换: 总模式 -> " + name);
                ShowToast($"已切换：总模式 → {name}");
                await RefreshLiveAsync();
            }
            catch (Exception ex) { ShowToast("托盘切换失败：" + ex.Message, 4200); }
        }));

        AppServices.Kernel.StateChanged += () => Dispatcher.BeginInvoke(new Action(OnKernelStateChanged));
        AppServices.Kernel.Output += line => LogStore.Add(line);
        ThemeManager.ThemeChanged += OnThemeChangedInternal;
        AppServices.Updates.Notify += msg => Dispatcher.BeginInvoke(new Action(async () =>
        {
            AppLog.Write("[更新] " + msg);
            if (IsVisible) ShowToast(msg, 5200);
            if (_current == "settings") await ExistingSettings.RefreshAsync();
        }));
        AppServices.Updates.KernelInstalled += () => Dispatcher.BeginInvoke(new Action(async () =>
        {
            await OnKernelUpdatedAsync();
            if (IsVisible) ShowToast("Smart 内核已更新并生效", 4000);
        }));


        Closing += OnClosing;
        SourceInitialized += OnSourceInitialized;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) }; // 每 2 秒一次轻量刷新，降低 UI 线程与渲染压力
        _timer.Tick += OnTimerTick;
        _timer.Start();

        try { AppLog.Write("WPF 渲染级别: Tier " + (RenderCapability.Tier >> 16) + "（2=硬件加速，0=软件渲染）"); } catch { }
        _ready = true;
        NavOverview.IsChecked = true;
        ShowPage("overview");
        UpdateProxyUi();
    }

    private void OnSourceInitialized(object sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            ApplyDwmTheme(hwnd);
        }
        catch { }
    }

    public static bool IsAdmin()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    private void ApplyDwmTheme(IntPtr hwnd)
    {
        try
        {
            int dark = ThemeManager.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch { }
    }

    // ================= 启动与生命周期 =================

    public async Task InitializeAsync(bool autostart)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (!File.Exists(AppPaths.CoreExe)) throw new FileNotFoundException("找不到内核 core/mihomo-smart.exe");
            if (!File.Exists(AppPaths.ConfigPath)) throw new FileNotFoundException("找不到配置 core/config.yaml");

            ConfigService.EnsureAppReady(AppServices.Settings.Current.AllowLan);
            bool isAdmin = IsAdmin();
            bool wantTun = !App.InShotMode && isAdmin && (App.StartTunOnLaunch || AppServices.Settings.Current.TunEnabled);
            bool tunFallback = false;
            // 仅在配置里的 tun.enable 与目标不一致时才改写 450KB 的 config.yaml
            try { if (ConfigService.ReadTunEnabled() != wantTun) ConfigService.SetTunEnabled(wantTun); } catch (Exception ex) { AppLog.Write("写入 TUN 配置失败: " + ex.Message); }
            LogStore.Add("[BoxProxyPC] 正在启动 Smart 内核…" + (wantTun ? "（含 TUN 模式，管理员）" : "（系统代理模式）"));
            try
            {
                await AppServices.Kernel.StartAsync();
                TunEnabled = wantTun;
                if (wantTun && !await WaitTunStateAsync(true))
                    throw new InvalidOperationException("内核未启用 TUN（请检查管理员权限、core/wintun.dll 与内核日志）");
                if (wantTun) { AppServices.Settings.Current.TunEnabled = true; AppServices.Settings.Save(); }
            }
            catch (Exception tunEx) when (wantTun)
            {
                AppLog.Write("TUN 启动失败，回退系统代理模式: " + tunEx);
                try { await AppServices.Kernel.StopAsync(); } catch { }
                ConfigService.SetTunEnabled(false);
                TunEnabled = false;
                AppServices.Settings.Current.TunEnabled = false; AppServices.Settings.Save();
                await AppServices.Kernel.StartAsync();
                tunFallback = true;
                LastStartupError = "TUN 启动失败，已回退：" + tunEx.Message;
            }
            long kernelReadyMs = sw.ElapsedMilliseconds;
            StartTrafficStream();

            // 内核 API 就绪后立刻设置系统代理（不等规则/节点统计）
            if (AppServices.Settings.Current.AutoEnableSystemProxy && !App.InShotMode)
            {
                try { AppServices.SysProxy.Enable(); AppServices.Settings.Save(); }
                catch (Exception ex) { AppLog.Write("自动开启系统代理失败: " + ex.Message); }
            }
            UpdateProxyUi();

            // 第一屏：代理策略、连接、规则统计与内存全部并行获取，随后立即刷新 UI
            try
            {
                var tp = AppServices.Api.GetProxiesAsync();
                var tc = AppServices.Api.GetConnectionsAsync();
                var ts = RefreshStaticInfoAsync();
                await Task.WhenAll(tp, tc, ts);
                LatestProxies = tp.Result;
                LatestConnections = tc.Result;
                ActiveConnections = LatestConnections.Items.Count;
                TotalDown = LatestConnections.DownloadTotal;
                TotalUp = LatestConnections.UploadTotal;
                apiReadyFirstScreen = true;
            }
            catch (Exception ex) { AppLog.Write("首屏数据获取失败（2 秒后定时刷新会重试）: " + ex.Message); }
            LatestMemory = GetKernelWorkingSet();
            if (App.InstallTaskOnLaunch && IsAdmin())
            {
                try
                {
                    AutoStartManager.InstallTask();
                    AppServices.Settings.Current.RunAsServiceTask = true;
                    AppServices.Settings.Current.AutoStart = false;
                    AppServices.Settings.Save();
                    AutoStartManager.SetEnabled(false);
                    AppLog.Write("已通过管理员重启完成开机无感 TUN 计划任务配置");
                    ShowToast("已配置开机无感 TUN：登录后高权限静默启动并自动开启 TUN", 4200);
                }
                catch (Exception ex) { AppLog.Write("配置开机无感 TUN 计划任务失败: " + ex.Message); ShowToast("配置计划任务失败：" + ex.Message, 4800); }
            }
            LogStore.Add("[BoxProxyPC] 客户端就绪");
            UpdateGlobalUi(apiReadyFirstScreen);
            await RefreshCurrentPageAsync();
            AppLog.Write($"启动耗时: 自进程入口 {App.SinceLaunch.ElapsedMilliseconds}ms；Initialize 开始→内核API {kernelReadyMs}ms，→首屏数据 {sw.ElapsedMilliseconds}ms（TUN={wantTun}）");
            if (!App.InShotMode)
            {
                AppServices.Updates.StartPeriodicChecks();
                _ = AppServices.Updates.RunStartupChecksAsync(autostart);
            }
            if (tunFallback) { if (!autostart) ShowToast("TUN 启动失败，已回退到系统代理模式：" + LastStartupError, 6000); }
            else if (!autostart)
            {
                ShowToast("Smart 内核已就绪 · " + (TunEnabled ? "TUN 模式已开启" : "智能选择已接管"), 3200);
                AppServices.Tray.ShowBalloon("BoxProxy Smart 已启动", "已驻留系统托盘：双击/左键托盘图标打开主界面，右键可开关系统代理、重启内核或退出。");
            }
        }
        catch (Exception ex)
        {
            LastStartupError = ex.Message;
            AppLog.Write("初始化失败: " + ex);
            UpdateGlobalUi(false);
            if (!autostart) ShowToast("启动失败：" + ex.Message, 6000);
        }
    }

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (_ticking) return;
        _ticking = true;
        try { await TickAsync(); }
        catch (Exception ex) { AppLog.Write("定时刷新异常: " + ex.Message); }
        finally { _ticking = false; }
    }

    private async Task TickAsync()
    {
        _tickCount++;
        // 窗口隐藏到托盘或最小化时不做任何 UI 轮询，只保留极轻量的流量流读取
        if (!IsVisible || WindowState == WindowState.Minimized) return;

        bool running = AppServices.Kernel.IsRunning;
        bool apiOk = false;
        if (running)
        {
            bool wantProxies = _current == "overview" || _current == "nodes";
            bool wantConns = _current == "conns" || _current == "overview";
            bool fetchProxies = wantProxies && (_tickCount % 2 == 0 || LatestProxies.Count == 0); // 约每 4 秒
            bool fetchConns = wantConns && (_current == "conns" ? true : _tickCount % 2 == 0);   // 连接页 2 秒，概览 4 秒
            Task<Dictionary<string, ProxyInfo>> tp = fetchProxies ? AppServices.Api.GetProxiesAsync() : null;
            Task<ConnectionsSnapshot> tc = fetchConns ? AppServices.Api.GetConnectionsAsync() : null;
            if (tp != null || tc != null)
            {
                var tasks = new List<Task>();
                if (tp != null) tasks.Add(tp);
                if (tc != null) tasks.Add(tc);
                try
                {
                    await Task.WhenAll(tasks);
                    if (tp != null && tp.Status == TaskStatus.RanToCompletion) { LatestProxies = tp.Result; apiOk = true; }
                    if (tc != null && tc.Status == TaskStatus.RanToCompletion)
                    {
                        LatestConnections = tc.Result;
                        ActiveConnections = LatestConnections.Items.Count;
                        TotalDown = LatestConnections.DownloadTotal;
                        TotalUp = LatestConnections.UploadTotal;
                    }
                }
                catch (Exception ex) { AppLog.Write("刷新内核数据失败: " + ex.Message); }
            }
            if (_tickCount % 6 == 0)
            {
                LatestMemory = GetKernelWorkingSet();
            }
            if (_current == "rules" && _tickCount % 6 == 0)
            {
                try { LatestMode = (await AppServices.Api.GetModeAsync()).ToLowerInvariant(); } catch { }
            }
        }
        if (running) CheckProxyGuard();
        UpdateGlobalUi(apiOk);

        try
        {
            if (_current == "overview") await PageOverview.RefreshAsync();
            else if (_current == "conns") await PageConns.RefreshAsync();
            else if (_current == "smart" && _tickCount % 5 == 0) await PageSmart.RefreshAsync();
        }
        catch (Exception ex) { AppLog.Write("页面自动刷新失败: " + ex.Message); }
    }

    /// <summary>切换节点/测速/订阅更新后立即拉一次最新数据并刷新当前页。</summary>
    public async Task RefreshLiveAsync()
    {
        try
        {
            if (AppServices.Kernel.IsRunning)
            {
                var tp = AppServices.Api.GetProxiesAsync();
                var tc = AppServices.Api.GetConnectionsAsync();
                await Task.WhenAll(tp, tc);
                LatestProxies = tp.Result;
                LatestConnections = tc.Result;
                ActiveConnections = LatestConnections.Items.Count;
                TotalDown = LatestConnections.DownloadTotal;
                TotalUp = LatestConnections.UploadTotal;
                LatestMemory = GetKernelWorkingSet();
            }
        }
        catch (Exception ex) { AppLog.Write("即时刷新失败: " + ex.Message); }
        UpdateGlobalUi(true);
        await RefreshCurrentPageAsync();
    }

    /// <summary>内核被更新/替换后：重启数据流、刷新静态信息与当前页。</summary>
    public async Task OnKernelUpdatedAsync()
    {
        StartTrafficStream();
        try
        {
            LatestProxies = await AppServices.Api.GetProxiesAsync();
            LatestConnections = await AppServices.Api.GetConnectionsAsync();
        }
        catch { }
        ActiveConnections = LatestConnections.Items.Count;
        await RefreshStaticInfoAsync();
        UpdateGlobalUi(true);
        await RefreshCurrentPageAsync();
    }

    private async Task RefreshStaticInfoAsync()
    {
        try
        {
            var tr = AppServices.Api.GetRulesAsync();
            var tpr = AppServices.Api.GetRuleProvidersAsync();
            await Task.WhenAll(tr, tpr);
            LatestRuleCount = tr.Result.Count;
            var rp = tpr.Result;
            LatestRuleProviderCount = rp.Count;
            LatestRuleSetCount = rp.Count(p => p.RuleCount > 0 || p.VehicleType.Length > 0) > 0 ? rp.Count : rp.Count;
            LatestRuleSetCount = rp.Count;
        }
        catch (Exception ex) { AppLog.Write("静态信息刷新失败: " + ex.Message); }
    }

    private void StartTrafficStream()
    {
        try { _trafficCts?.Cancel(); } catch { }
        _trafficCts = new CancellationTokenSource();
        var ct = _trafficCts.Token;
        _ = Task.Run(async () =>
        {
            await AppServices.Api.StreamTrafficAsync(sample =>
            {
                lock (_histLock)
                {
                    LastDownSpeed = sample.Down;
                    LastUpSpeed = sample.Up;
                    _downHist.Add(sample.Down); if (_downHist.Count > 60) _downHist.RemoveAt(0);
                    _upHist.Add(sample.Up); if (_upHist.Count > 60) _upHist.RemoveAt(0);
                    TrafficSequence++;
                }
            }, ct);
        });
    }

    public void SnapshotHistory(out long[] down, out long[] up)
    {
        lock (_histLock) { down = _downHist.ToArray(); up = _upHist.ToArray(); }
    }

    private void OnKernelStateChanged()
    {
        UpdateGlobalUi();
        if (!AppServices.Kernel.IsRunning && !App.Instance.IsExiting && _ready)
        {
            if (!App.Instance.IsAutostart) ShowToast("内核已停止运行", 3500);
        }
    }

    public async Task<bool> RestartKernelAsync(bool userInitiated)
    {
        if (_restarting) return false;
        _restarting = true;
        try
        {
            if (userInitiated) ShowToast("正在重启 Smart 内核…", 1500);
            ConfigService.EnsureAppReady(AppServices.Settings.Current.AllowLan);
            await AppServices.Kernel.RestartAsync();
            StartTrafficStream();
            await RefreshStaticInfoAsync();
            UpdateGlobalUi();
            await RefreshCurrentPageAsync();
            if (userInitiated) ShowToast("内核已重启 · Smart 选路恢复");
            return true;
        }
        catch (Exception ex)
        {
            LastStartupError = ex.Message;
            AppLog.Write("重启内核失败: " + ex);
            UpdateGlobalUi();
            if (userInitiated) ShowToast("重启失败：" + ex.Message, 5500);
            return false;
        }
        finally { _restarting = false; }
    }

    // ================= 全局状态刷新 =================

    private void UpdateGlobalUi(bool apiOk = false)
    {
        var s = AppServices.Settings.Current;
        bool running = AppServices.Kernel.IsRunning;
        bool proxyOn = AppServices.SysProxy.IsEnabledByUs();

        Brush green = TryFindResource("GreenBrush") as Brush ?? Brushes.Green;
        Brush red = TryFindResource("RedBrush") as Brush ?? Brushes.Red;
        DotConn.Fill = running ? green : red;
        DotStatus.Fill = running ? green : red;

        string chainText = "总模式 → 智能选择 · Smart · LightGBM";
        string now = "";
        if (running && LatestProxies.Count > 0)
        {
            if (LatestProxies.TryGetValue("总模式", out var root) && !string.IsNullOrEmpty(root.Now)) now = root.Now;
            if (!string.IsNullOrEmpty(now)) chainText = $"总模式 → {now}" + (now == "智能选择" ? " · Smart · LightGBM" : "");
            TxtConnStatus.Text = "已连接";
            TxtConnSub.Text = now == "智能选择" ? "Smart 选路运行中" : "已连接 · 当前 " + now;
            int lat = GetExitDelay();
            TxtSideLatency.Text = lat > 0 ? lat.ToString() : "--";
            TxtStatusRun.Text = "运行中";
            TxtKernelCardTitle.Text = now == "智能选择" ? "Smart 选路正常" : "内核运行中";
            TxtKernelCardModel.Text = "已加载";
        }
        else
        {
            TxtConnStatus.Text = running ? "正在连接" : "未连接";
            TxtConnSub.Text = running ? "等待 API 就绪" : "内核未运行";
            TxtSideLatency.Text = "--";
            TxtStatusRun.Text = running ? "启动中" : "已停止";
            TxtKernelCardTitle.Text = running ? "内核启动中" : "内核未运行";
            TxtKernelCardModel.Text = "等待内核";
        }

        string ver = AppServices.Kernel.KernelVersion;
        if (string.IsNullOrEmpty(ver) && running) ver = "alpha-smart";
        TxtKernelCardVer.Text = string.IsNullOrEmpty(ver) ? "alpha-smart" : ver;
        TxtStatusVersion.Text = string.IsNullOrEmpty(ver) ? "alpha-smart" : ver;
        TxtStatusChain.Text = chainText;
        TxtStatusRules.Text = "规则 " + (LatestRuleCount > 0 ? LatestRuleCount.ToString() : "--");
        TxtStatusMem.Text = "内存 " + (LatestMemory > 0 ? AppPaths.FormatBytes(LatestMemory) : "--");
        TxtKernelCardRules.Text = LatestRuleProviderCount > 0 ? $"{LatestRuleProviderCount} / {LatestRuleProviderCount}" : "-- / --";
        TxtNavRules.Text = LatestRuleCount > 0 ? LatestRuleCount.ToString() : "106";
        TxtNavConns.Text = ActiveConnections.ToString();

        int nodeCount = LatestProxies.Values.Count(p => !p.IsGroup);
        TxtNavNodes.Text = nodeCount > 0 ? nodeCount.ToString() : "163";
        TxtStatusNodes.Text = "节点 " + (nodeCount > 0 ? nodeCount.ToString() : "--");

        SwSystemProxy.IsChecked = proxyOn;
        SwTun.IsChecked = TunEnabled;
        string tip = $"BoxProxy Smart · {(running ? "已连接" : "未连接")}" + (proxyOn ? " · 系统代理已开" : "");
        string speed = running ? $"↓{AppPaths.FormatSpeed(LastDownSpeed)} ↑{AppPaths.FormatSpeed(LastUpSpeed)}" : "";
        AppServices.Tray.UpdateStatus(tip, running, proxyOn, speed);
    }

    /// <summary>系统代理守护：开启系统代理后，若被其它程序改成别的地址或关闭，自动恢复为 127.0.0.1:7890 并提示。</summary>
    private void CheckProxyGuard()
    {
        var s = AppServices.Settings.Current;
        if (!s.AutoEnableSystemProxy || !s.ProxyGuard || App.InShotMode || _guardBusy) return;
        try
        {
            if (AppServices.SysProxy.IsEnabledByUs()) return;
            if ((DateTime.Now - _lastGuardAt).TotalMilliseconds < 5000) return;
            _lastGuardAt = DateTime.Now;
            _guardBusy = true;
            string curServer = NativeRegistry.GetString(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyServer") ?? "(未设置)";
            AppServices.SysProxy.Enable();
            if ((DateTime.Now - _lastGuardLogAt).TotalSeconds > 20)
            {
                _lastGuardLogAt = DateTime.Now;
                AppLog.Write($"系统代理守护：检测到系统代理被改为 {curServer}，已自动恢复为 127.0.0.1:7890");
                if (IsVisible) ShowToast("系统代理被其他程序修改，已自动恢复为 127.0.0.1:7890", 3800);
                AppServices.Tray.ShowBalloon("系统代理守护", "检测到系统代理被其他程序修改，已自动恢复为 127.0.0.1:7890");
            }
        }
        catch (Exception ex) { AppLog.Write("系统代理守护恢复失败: " + ex.Message); }
        finally { _guardBusy = false; }
    }

    private static long GetKernelWorkingSet()
    {
        try
        {
            long sum = 0;
            foreach (var p in Process.GetProcessesByName("mihomo-smart"))
            {
                try { sum += p.WorkingSet64; } catch { } finally { p.Dispose(); }
            }
            return sum;
        }
        catch { return 0; }
    }

    private int GetExitDelay()
    {
        try
        {
            if (LatestProxies.TryGetValue("智能选择", out var smart) && smart.Delay > 0) return smart.Delay;
            // Smart 组自身 history 通常为空；用最近一条走 Smart 的真实承载节点延迟
            foreach (var c in LatestConnections.Items)
            {
                if (!c.Chains.Contains("智能选择") || string.IsNullOrEmpty(c.ExitNode)) continue;
                if (LatestProxies.TryGetValue(c.ExitNode, out var np) && np.Delay > 0) return np.Delay;
            }
            // 空闲无活动连接时：取 Smart 候选中已测速的最低延迟
            if (LatestProxies.TryGetValue("智能选择", out var sg))
            {
                int best = 0;
                foreach (var n in sg.All)
                    if (LatestProxies.TryGetValue(n, out var np) && np.Delay > 0 && (best == 0 || np.Delay < best)) best = np.Delay;
                return best;
            }
        }
        catch { }
        return 0;
    }

    private readonly Dictionary<string, DateTime> _delayProbeAt = new();
    /// <summary>节点尚未有测速历史时，主动向内核请求一次单节点延迟（15 秒内不重复）。</summary>
    public async Task RequestNodeDelayAsync(string nodeName)
    {
        if (string.IsNullOrEmpty(nodeName) || !AppServices.Kernel.IsRunning) return;
        lock (_delayProbeAt)
        {
            if (_delayProbeAt.TryGetValue(nodeName, out var last) && (DateTime.Now - last).TotalSeconds < 15) return;
            _delayProbeAt[nodeName] = DateTime.Now;
        }
        try
        {
            var res = await AppServices.Api.GetDelayAsync(nodeName, AppServices.Settings.Current.TestUrl, 4000, false);
            if (res.Ok) LatestProxies = await AppServices.Api.GetProxiesAsync();
        }
        catch { }
    }

    /// <summary>解析出口：总模式(策略选择) → 智能选择 → 实际承载节点；同时解析当前连接命中的入口路由分组（如 漏网之鱼 / Microsoft）。</summary>
    public void GetCurrentExit(Dictionary<string, ProxyInfo> proxies, ConnectionsSnapshot conns, out string displayNode, out string fullNode, out string provider, out string chain, out string strategyNow, out string routeGroup, out string routeRule)
    {
        displayNode = "Smart 自动选择"; fullNode = ""; provider = ""; chain = "总模式 → 智能选择"; strategyNow = ""; routeGroup = ""; routeRule = "";
        if (proxies == null || !proxies.TryGetValue("总模式", out var root)) return;
        strategyNow = root.Now ?? "";
        var parts = new List<string> { "总模式" };
        string cur = root.Now;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
        {
            parts.Add(cur);
            if (cur == "智能选择")
            {
                chain = string.Join(" → ", parts);
                var c = conns?.Items.FirstOrDefault(x => x.Chains.Contains("智能选择") && !string.IsNullOrEmpty(x.ExitNode));
                if (c != null)
                {
                    fullNode = c.ExitNode;
                    provider = ExtractProvider(fullNode);
                    displayNode = string.IsNullOrEmpty(provider) ? fullNode : System.Text.RegularExpressions.Regex.Replace(fullNode, @"^\[[^\]]+\]\s*", "");
                    routeGroup = string.IsNullOrEmpty(c.EntryGroup) ? "漏网之鱼" : c.EntryGroup;
                    routeRule = string.IsNullOrEmpty(c.RulePayload) ? (c.Rule ?? "") : $"{c.Rule} {c.RulePayload}";
                }
                else
                {
                    // 空闲无 Smart 连接：以候选里已测速的最低延迟节点作为待命展示；默认路由为兜底组 漏网之鱼
                    if (proxies.TryGetValue("智能选择", out var smart) && smart.All.Count > 0)
                    {
                        string best = null; int bestDelay = int.MaxValue;
                        foreach (var n in smart.All)
                            if (proxies.TryGetValue(n, out var np) && np.Delay > 0 && np.Delay < bestDelay) { best = n; bestDelay = np.Delay; }
                        if (best != null)
                        {
                            fullNode = best;
                            provider = ExtractProvider(best);
                            displayNode = string.IsNullOrEmpty(provider) ? best : System.Text.RegularExpressions.Regex.Replace(best, @"^\[[^\]]+\]\s*", "");
                        }
                    }
                    routeGroup = proxies.ContainsKey("漏网之鱼") ? "漏网之鱼" : "待命中";
                    routeRule = "MATCH";
                }
                return;
            }
            if (!proxies.TryGetValue(cur, out var p) || !p.IsGroup) break;
            if (p.Type == "Smart") { chain = string.Join(" → ", parts); routeGroup = FirstRouteGroup(proxies, conns, "总模式"); return; }
            cur = p.Now;
        }
        chain = string.Join(" → ", parts);
        if (!string.IsNullOrEmpty(cur) && proxies.TryGetValue(cur, out var last) && !last.IsGroup)
        {
            fullNode = cur;
            provider = ExtractProvider(cur);
            displayNode = string.IsNullOrEmpty(provider) ? cur : System.Text.RegularExpressions.Regex.Replace(cur, @"^\[[^\]]+\]\s*", "");
        }
        else if (!string.IsNullOrEmpty(cur)) displayNode = cur;
        routeGroup = FirstRouteGroup(proxies, conns, "总模式");
        var cc = conns?.Items.FirstOrDefault(x => x.Chains.Contains("总模式"));
        if (cc != null) routeRule = string.IsNullOrEmpty(cc.RulePayload) ? (cc.Rule ?? "") : $"{cc.Rule} {cc.RulePayload}";
    }

    private static string FirstRouteGroup(Dictionary<string, ProxyInfo> proxies, ConnectionsSnapshot conns, string viaGroup)
    {
        var c = conns?.Items.FirstOrDefault(x => x.Chains.Contains(viaGroup) && !string.IsNullOrEmpty(x.EntryGroup));
        if (c != null) return c.EntryGroup;
        return proxies != null && proxies.ContainsKey("漏网之鱼") ? "漏网之鱼" : "待命中";
    }

    public static string ExtractProvider(string nodeName)
    {
        var m = System.Text.RegularExpressions.Regex.Match(nodeName ?? "", @"^\[([^\]]+)\]");
        return m.Success ? m.Groups[1].Value : "";
    }

    // ================= 页面切换 =================

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _navSyncing) return;
        if (sender is RadioButton rb && rb.Tag is string key) ShowPage(key);
    }

    private bool _navSyncing;
    public void ShowPage(string key)
    {
        if (!_ready) return;
        _current = key;
        foreach (var kv in _pageCache) kv.Value.Visibility = Visibility.Collapsed;
        if (GetPageForKey(key) is FrameworkElement currentPage) currentPage.Visibility = Visibility.Visible;
        _navSyncing = true;
        if (key == "overview") NavOverview.IsChecked = true;
        else if (key == "smart") NavSmart.IsChecked = true;
        else if (key == "nodes") NavNodes.IsChecked = true;
        else if (key == "subs") NavSubs.IsChecked = true;
        else if (key == "profiles") NavProfiles.IsChecked = true;
        else if (key == "rules") NavRules.IsChecked = true;
        else if (key == "conns") NavConns.IsChecked = true;
        else if (key == "logs") NavLogs.IsChecked = true;
        else if (key == "settings") NavSettings.IsChecked = true;
        _navSyncing = false;

        (string title, string sub) = key switch
        {
            "overview" => ("概览", "规则模式 · 出站由 总模式 → 智能选择 决定"),
            "smart" => ("智能选择", "Smart 策略组 · LightGBM 权重与 policy-priority"),
            "nodes" => ("节点与策略组", "手动切换策略组 / 查看全部节点与延迟"),
            "subs" => ("订阅", "proxy-providers · 订阅源与缓存刷新"),
            "profiles" => ("配置档", "多套完整配置快照 · 新建 / 应用切换 / 覆盖保存 / 删除（切换自动快照+失败回滚）"),
            "rules" => ("分流规则", "规则模式 · rules 与 rule-providers"),
            "conns" => ("连接", "实时活动连接与累计流量"),
            "logs" => ("运行日志", "内核输出与客户端运行事件"),
            "settings" => ("设置", "启动与后台、外观、内核端口、备份与恢复"),
            _ => ("BoxProxy Smart", "")
        };
        TxtPageTitle.Text = title;
        TxtPageSub.Text = sub;
        _ = RefreshLiveAsync();
    }

    public async Task RefreshCurrentPageAsync()
    {
        try
        {
            IRefreshablePage page = GetPageForKey(_current);
            if (page != null) await page.RefreshAsync();
        }
        catch (Exception ex) { AppLog.Write($"刷新页面 {_current} 失败: {ex.Message}"); }
    }

    // ================= 系统代理 / 内核操作 =================

    public async Task SetSystemProxyAsync(bool enable, bool persist)
    {
        try
        {
            if (enable)
            {
                if (!AppServices.Kernel.IsRunning) throw new InvalidOperationException("内核尚未运行");
                AppServices.SysProxy.Enable();
            }
            else AppServices.SysProxy.Disable(true);
            if (persist)
            {
                AppServices.Settings.Current.AutoEnableSystemProxy = enable;
                AppServices.Settings.Save();
            }
            UpdateProxyUi();
            if (IsVisible) ShowToast(enable ? "系统代理已开启（127.0.0.1:7890）" : "系统代理已关闭并还原原设置");
        }
        catch (Exception ex)
        {
            AppLog.Write("设置系统代理失败: " + ex.Message);
            if (IsVisible) ShowToast("系统代理设置失败: " + ex.Message, 5000);
        }
        ExistingSettings?.SyncSwitches();
    }

    public void UpdateProxyUi()
    {
        SwSystemProxy.IsChecked = AppServices.SysProxy.IsEnabledByUs();
    }

    public async Task OnAfterRestoreAsync()
    {
        var s = AppServices.Settings.Current;
        ThemeManager.Apply(s.Theme);
        ExistingSettings?.SyncSwitches();
        try
        {
            if (s.AutoEnableSystemProxy)
            {
                if (!AppServices.SysProxy.IsEnabledByUs()) { AppServices.SysProxy.Enable(); AppServices.Settings.Save(); }
            }
            else if (AppServices.SysProxy.IsEnabledByUs()) AppServices.SysProxy.Disable(true);
        }
        catch (Exception ex) { AppLog.Write("恢复后同步系统代理失败: " + ex.Message); }
        StartTrafficStream();
        await RefreshStaticInfoAsync();
        UpdateProxyUi();
        UpdateGlobalUi();
        await RefreshCurrentPageAsync();
    }

    public async Task<bool> ReloadWeightsAndRestartAsync(List<WeightItem> items)
    {
        try
        {
            ConfigService.SaveWeights(items);
            AppLog.Write("已写入新的 Smart 权重: " + ConfigService.BuildPolicyPriority(items));
            return await RestartKernelAsync(false);
        }
        catch (Exception ex)
        {
            AppLog.Write("保存权重失败: " + ex);
            ShowToast("保存权重失败: " + ex.Message, 5000);
            return false;
        }
    }

    // ================= 标题栏 / 托盘 / 退出 =================

    private void OnMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaxClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private bool _closeDialogOpen;

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (App.Instance.IsExiting) return;
        e.Cancel = true;
        if (_closeDialogOpen) return;
        _closeDialogOpen = true;
        _ = HandleCloseRequestAsync();
    }

    /// <summary>点击标题栏 × / Alt+F4 的统一入口：默认弹选择框；最小化到托盘保持内核与代理，退出/取消按用户选择处理。</summary>
    private async Task HandleCloseRequestAsync()
    {
        try
        {
            var s = AppServices.Settings.Current;
            if (!s.AskOnClose)
            {
                if (s.CloseToTray) MinimizeToTray();
                else await App.Instance.ExitAppAsync();
                return;
            }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            var dlg = new Views.CloseChoiceDialog(this, s.CloseToTray) { Owner = this };
            dlg.ShowDialog();
            AppLog.Write($"关闭选择框：选择={dlg.Choice}，记住={dlg.Remember}");
            if (dlg.Choice == CloseChoice.MinimizeToTray)
            {
                if (dlg.Remember) { s.AskOnClose = false; s.CloseToTray = true; AppServices.Settings.Save(); }
                MinimizeToTray();
            }
            else if (dlg.Choice == CloseChoice.ExitApp)
            {
                if (dlg.Remember) { s.AskOnClose = false; s.CloseToTray = false; AppServices.Settings.Save(); }
                await App.Instance.ExitAppAsync();
            }
            // Cancel：什么都不做，保持窗口打开
        }
        catch (Exception ex)
        {
            AppLog.Write("关闭选择框处理异常: " + ex);
        }
        finally
        {
            _closeDialogOpen = false;
            try { ExistingSettings?.SyncSwitches(); } catch { }
        }
    }

    public void MinimizeToTray()
    {
        // 先确认原生托盘图标真的注册成功；失败则退回任务栏最小化，绝不把窗口藏到找不到的地方
        if (!AppServices.Tray.EnsureRegistered())
        {
            WindowState = WindowState.Minimized;
            ShowToast("托盘图标注册失败，已最小化到任务栏（请看 data\\logs\\app.log）", 5200);
            return;
        }
        _timer.Stop();
        WindowState = WindowState.Normal;
        Hide();
        try { AppServices.Tray.ShowBalloon("BoxProxy Smart", "已最小化到系统托盘：内核与系统代理仍在后台运行，双击托盘图标可重新打开。"); } catch { }
    }

    public void ShowFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        Activate();
        Topmost = true; Topmost = false;
        Focus();
        if (!_timer.IsEnabled) _timer.Start();
        _ = RefreshLiveAsync();
    }

    private async void OnTunClick(object sender, RoutedEventArgs e)
    {
        bool desired = SwTun.IsChecked == true;
        await SetTunAsync(desired);
    }

    /// <summary>开启/关闭真实 TUN（mihomo tun + wintun.dll）。非管理员时提示并以管理员身份重启客户端。</summary>
    private static async Task<bool> WaitTunStateAsync(bool expected, int timeoutMs = 4000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            bool cur = await AppServices.Api.GetTunEnabledAsync();
            if (cur == expected) return true;
            await Task.Delay(200);
        }
        return false;
    }

    public async Task SetTunAsync(bool enable)
    {
        if (_tunBusy) return;
        _tunBusy = true;
        try
        {
            if (enable && !IsAdmin())
            {
                var r = MessageBox.Show("TUN 模式需要管理员权限（创建虚拟网卡并接管路由）。\n\n将保存设置，并以管理员身份重新启动客户端、自动开启 TUN 模式。是否继续？\n（会弹出一次 Windows UAC 确认框）", "启用 TUN 模式", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r == MessageBoxResult.Yes)
                {
                    AppServices.Settings.Current.TunEnabled = true;
                    AppServices.Settings.Save();
                    await RelaunchElevatedAsync("--tun-on");
                }
                else { SwTun.IsChecked = false; }
                return;
            }
            if (!AppServices.Kernel.IsRunning) throw new InvalidOperationException("内核尚未运行");
            ShowToast(enable ? "正在开启 TUN 模式…" : "正在关闭 TUN 模式…", 1500);
            ConfigService.SetTunEnabled(enable);
            try
            {
                await AppServices.Kernel.RestartAsync();
                bool actual = await WaitTunStateAsync(enable);
                if (!actual) throw new InvalidOperationException(enable ? "内核未报告 TUN 已开启（检查 core/wintun.dll、管理员权限与内核日志）" : "内核未确认 TUN 已关闭");
            }
            catch (Exception ex)
            {
                AppLog.Write("切换 TUN 失败，回退: " + ex.Message);
                try { await AppServices.Kernel.StopAsync(); } catch { }
                ConfigService.SetTunEnabled(false);
                try { await AppServices.Kernel.StartAsync(); } catch { }
                TunEnabled = false;
                AppServices.Settings.Current.TunEnabled = false; AppServices.Settings.Save();
                throw new InvalidOperationException("无法开启 TUN 模式，已回退到系统代理模式：" + ex.Message, ex);
            }
            TunEnabled = enable;
            AppServices.Settings.Current.TunEnabled = enable;
            AppServices.Settings.Save();
            StartTrafficStream();
            await RefreshStaticInfoAsync();
            UpdateGlobalUi();
            await RefreshCurrentPageAsync();
            ShowToast(enable ? "TUN 模式已开启：TCP/UDP 全局流量经 Smart 内核接管" : "TUN 模式已关闭（流量不再走虚拟网卡）", 3600);
        }
        catch (Exception ex)
        {
            AppLog.Write("TUN 操作失败: " + ex.Message);
            ShowToast(ex.Message, 5500);
        }
        finally
        {
            _tunBusy = false;
            SwTun.IsChecked = TunEnabled;
        }
    }

    public async Task RelaunchElevatedAsync(string extraArgs)
    {
        try
        {
            _timer.Stop();
            try { _trafficCts?.Cancel(); } catch { }
            try { if (AppServices.SysProxy.IsEnabledByUs()) AppServices.SysProxy.Disable(true); } catch { }
            try { await AppServices.Kernel.StopAsync(); } catch { }
            string exe = Path.Combine(AppPaths.BaseDir, "BoxProxyPC.exe");
            var psi = new ProcessStartInfo
            {
                FileName = exe, Arguments = extraArgs, WorkingDirectory = AppPaths.BaseDir,
                UseShellExecute = true, Verb = "runas"
            };
            Process.Start(psi);
            await App.Instance.ExitAppAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write("以管理员身份重启失败: " + ex.Message);
            ShowToast("以管理员身份重启失败（可能取消了 UAC）：" + ex.Message, 5000);
            try { await AppServices.Kernel.StartAsync(); StartTrafficStream(); } catch { }
            if (!_timer.IsEnabled) _timer.Start();
            UpdateGlobalUi();
        }
    }

    private async void OnSystemProxyClick(object sender, RoutedEventArgs e)
    {
        bool desired = SwSystemProxy.IsChecked == true;
        await SetSystemProxyAsync(desired, true);
    }

    private void OnOpenPanelClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("http://127.0.0.1:9090/ui") { UseShellExecute = true }); }
        catch (Exception ex) { ShowToast("无法打开面板: " + ex.Message); }
    }

    private async void OnRestartKernelClick(object sender, RoutedEventArgs e)
    {
        await RestartKernelAsync(true);
    }

    private void OnThemeChangedInternal()
    {
        try { ApplyDwmTheme(new WindowInteropHelper(this).Handle); } catch { }
        foreach (var p in _pageCache.Values.OfType<IRefreshablePage>()) p.OnThemeChanged();
        _ = RefreshCurrentPageAsync();
    }

    public void ScrollSettingsTo(double y) => PageSettings.ScrollToOffset(y);

    public void CaptureToPng(string path)
    {
        try
        {
            UpdateLayout();
            var root = (FrameworkElement)Content;
            root.UpdateLayout();
            double w = root.ActualWidth, h = root.ActualHeight;
            if (w < 10 || h < 10) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var rtb = new RenderTargetBitmap((int)Math.Round(w * dpi.DpiScaleX), (int)Math.Round(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        catch (Exception ex) { AppLog.Write("截图失败: " + ex.Message); }
    }

    public async Task PrepareExitAsync()
    {
        _timer?.Stop();
        try { _trafficCts?.Cancel(); } catch { }
        try { if (TunEnabled) ConfigService.SetTunEnabled(false); } catch { }
        try { if (AppServices.SysProxy.IsEnabledByUs()) AppServices.SysProxy.Disable(true); }
        catch (Exception ex) { AppLog.Write("退出时还原系统代理失败: " + ex.Message); }
        try { await AppServices.Kernel.StopAsync(); } catch (Exception ex) { AppLog.Write("退出时停止内核失败: " + ex.Message); }
        try { AppServices.Tray.Dispose(); } catch { }
        AppLog.Write("客户端退出");
    }

    public void ShowToast(string message, int ms = 2600)
    {
        if (!IsVisible) return;
        TxtToast.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(800, ms));
        _toastTimer.Start();
    }
}
