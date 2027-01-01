using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BoxProxyPC.Services;

namespace BoxProxyPC;

public partial class App : Application
{
    public static App Instance => (App)Current;
    public static readonly System.Diagnostics.Stopwatch SinceLaunch = System.Diagnostics.Stopwatch.StartNew();
    public bool IsAutostart { get; private set; }
    public static bool InShotMode { get; private set; }
    public static string ShotDir { get; private set; }
    public static bool StartTunOnLaunch { get; private set; }
    public static bool InstallTaskOnLaunch { get; private set; }
    public bool IsExiting { get; private set; }
    public MainWindow MainWin => MainWindow as MainWindow;

    private Mutex _mutex;
    private EventWaitHandle _showEvent;
    private int _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("UI 未处理异常: " + args.Exception);
            args.Handled = true;
            try { if (!IsAutostart && MainWin != null) MainWin.ShowToast("发生错误：" + args.Exception.Message); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => AppLog.Write("域未处理异常: " + args.ExceptionObject);

        if (e.Args.Any(a => a == "--selftest"))
        {
            IsAutostart = true;
            AppPaths.EnsureData();
            int si = Array.IndexOf(e.Args, "--selftest");
            string outFile = si + 1 < e.Args.Length ? e.Args[si + 1] : Path.Combine(AppPaths.LogsDir, "selftest.log");
            _ = RunSelfTestAndExitAsync(outFile);
            return;
        }
        IsAutostart = e.Args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
        SessionEnding += (_, _) => { IsExiting = true; }; // Windows 关机/注销时不弹关闭选择框，系统代理保持原状
        StartTunOnLaunch = e.Args.Any(a => string.Equals(a, "--tun-on", StringComparison.OrdinalIgnoreCase));
        InstallTaskOnLaunch = e.Args.Any(a => string.Equals(a, "--install-task", StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < e.Args.Length - 1; i++) if (e.Args[i] == "--shot") { InShotMode = true; ShotDir = e.Args[i + 1]; }
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { }

        bool createdNew = false;
        int attempts = (StartTunOnLaunch || InstallTaskOnLaunch) ? 50 : 1; // 管理员重启时等待旧实例退出并释放互斥体
        for (int i = 0; i < attempts; i++)
        {
            _mutex = new Mutex(true, @"Local\BoxProxyPC_SingleInstance", out createdNew);
            if (createdNew) break;
            _mutex.Dispose();
            Thread.Sleep(200);
        }
        if (!createdNew)
        {
            if (!IsAutostart)
            {
                try { using var ev = EventWaitHandle.OpenExisting(@"Local\BoxProxyPC_Show"); ev.Set(); } catch { }
            }
            Shutdown(0);
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BoxProxyPC_Show");
        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (_showEvent.WaitOne(400))
                        Dispatcher.BeginInvoke(new Action(() => MainWin?.ShowFromTray()));
                }
                catch { break; }
            }
        }) { IsBackground = true, Name = "BoxProxyPC.ShowListener" };
        listener.Start();

        try
        {
            AppPaths.EnsureData();
            AppServices.Initialize();
            // 预启动：先拉起 Smart 内核（内核自行加载约 200ms），与随后主题资源/WPF-UI 壳/主窗口构建并行
            if (!InShotMode)
            {
                try
                {
                    ConfigService.EnsureAppReady(AppServices.Settings.Current.AllowLan);
                    bool isAdmin = BoxProxyPC.MainWindow.IsAdmin();
                    bool wantTun = isAdmin && (StartTunOnLaunch || AppServices.Settings.Current.TunEnabled);
                    if (ConfigService.ReadTunEnabled() != wantTun) ConfigService.SetTunEnabled(wantTun);
                    _ = Task.Run(async () =>
                    {
                        try { await AppServices.Kernel.StartAsync(); }
                        catch (Exception ex) { AppLog.Write("预启动内核失败（稍后初始化会重试）: " + ex.Message); }
                    });
                }
                catch (Exception ex) { AppLog.Write("预启动准备失败: " + ex.Message); }
            }
            ThemeManager.Apply(AppServices.Settings.Current.Theme);
            if (!InShotMode && AppServices.Settings.Current.AutoStart && !AppServices.Settings.Current.RunAsServiceTask)
            {
                try { AutoStartManager.SetEnabled(true); } catch (Exception ex) { AppLog.Write("同步开机自启动失败: " + ex.Message); }
            }
            var win = new MainWindow();
            MainWindow = win;
            if (!IsAutostart || InShotMode)
            {
                win.Show();
                win.Activate();
            }
            if (InShotMode) _ = RunShotModeAsync(win, ShotDir);
            else _ = win.InitializeAsync(IsAutostart);
        }
        catch (Exception ex)
        {
            AppLog.Write("启动失败: " + ex);
            if (!IsAutostart) MessageBox.Show("BoxProxy Smart 启动失败：\n" + ex.Message, "BoxProxy Smart", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task RunSelfTestAndExitAsync(string outFile)
    {
        int code = 1;
        try { code = await SelfTest.RunAsync(outFile); }
        catch (Exception ex)
        {
            try { File.AppendAllText(outFile, "FATAL " + ex + "\r\n"); } catch { }
        }
        Shutdown(code);
    }

    private async Task RunShotModeAsync(MainWindow win, string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            await win.InitializeAsync(true);
            await Task.Delay(2200);
            var shots = new (string page, string theme, string name)[]
            {
                ("overview", "light", "overview-light"), ("overview", "dark", "overview-dark"),
                ("settings", "light", "settings-light"), ("settings", "dark", "settings-dark"),
                ("subs", "light", "subs-light"), ("profiles", "light", "profiles-light"), ("smart", "light", "smart-light"),
                ("nodes", "light", "nodes-light"), ("rules", "light", "rules-light"),
                ("conns", "light", "conns-light"), ("logs", "light", "logs-light")
            };
            foreach (var sh in shots)
            {
                AppLog.Write("shot start: " + sh.name);
                ThemeManager.Apply(sh.theme);
                win.ShowPage(sh.page);
                await Task.Delay(1300);
                win.CaptureToPng(Path.Combine(dir, sh.name + ".png"));
                AppLog.Write("shot saved: " + sh.name);
            }
            ThemeManager.Apply("light");
            win.ShowPage("settings");
            await Task.Delay(1000);
            win.ScrollSettingsTo(560);
            await Task.Delay(700);
            win.CaptureToPng(Path.Combine(dir, "settings-update-light.png"));
            win.ScrollSettingsTo(1250);
            await Task.Delay(700);
            win.CaptureToPng(Path.Combine(dir, "settings-backup-light.png"));
            // 关闭选择框样式稿（真实控件渲染）
            ThemeManager.Apply("light");
            var dlg = new Views.CloseChoiceDialog(win, true) { Owner = win };
            dlg.Show();
            await Task.Delay(800);
            if (dlg.Content is System.Windows.Controls.Grid gl) gl.Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0xE6,0xEE,0xFA), System.Windows.Media.Color.FromRgb(0xE2,0xE7,0xF6), 45);
            dlg.UpdateLayout();
            CaptureWindowToPng(dlg, Path.Combine(dir, "close-dialog-light.png"));
            dlg.Close();
            ThemeManager.Apply("dark");
            var dlgD = new Views.CloseChoiceDialog(win, true) { Owner = win };
            dlgD.Show();
            await Task.Delay(800);
            if (dlgD.Content is System.Windows.Controls.Grid gd) gd.Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x0B,0x13,0x24), System.Windows.Media.Color.FromRgb(0x12,0x1B,0x30), 45);
            dlgD.UpdateLayout();
            CaptureWindowToPng(dlgD, Path.Combine(dir, "close-dialog-dark.png"));
            dlgD.Close();
            ThemeManager.Apply("light");
            AppLog.Write("shot mode done: " + dir);
        }
        catch (Exception ex) { AppLog.Write("shot mode failed: " + ex); }
        await ExitAppAsync();
    }

    private static void CaptureWindowToPng(Window win, string path)
    {
        try
        {
            FrameworkElement root = (FrameworkElement)win.Content;
            root.UpdateLayout();
            double w = root.ActualWidth, h = root.ActualHeight;
            if (w < 10 || h < 10) { AppLog.Write($"弹框截图尺寸异常 {w}x{h}"); return; }
            var rtb = new RenderTargetBitmap((int)Math.Round(w), (int)Math.Round(h), 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
            AppLog.Write($"弹框截图完成: {w}x{h}");
        }
        catch (Exception ex) { AppLog.Write("弹框截图失败: " + ex.Message); }
    }

    public async Task ExitAppAsync()
    {
        if (Interlocked.Exchange(ref _exiting, 1) == 1) return;
        IsExiting = true;
        try
        {
            if (MainWin != null) await MainWin.PrepareExitAsync();
        }
        catch (Exception ex) { AppLog.Write("退出清理异常: " + ex.Message); }
        try { _showEvent?.Dispose(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        Shutdown(0);
    }
}
