using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public partial class SubscriptionsPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _busy;
    private List<ProviderInfo> _providers = new();
    private readonly HashSet<string> _expanded = new();

    public SubscriptionsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;
    private void Status(string msg) { if (Dispatcher.CheckAccess()) TxtSubsStatus.Text = msg; else Dispatcher.BeginInvoke(new Action(() => TxtSubsStatus.Text = msg)); }

    private static string FormatTime(string updatedAt)
    {
        if (string.IsNullOrEmpty(updatedAt)) return "未知";
        if (DateTime.TryParse(updatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t))
            return t.ToLocalTime().ToString("MM-dd HH:mm");
        return updatedAt.Length > 16 ? updatedAt.Substring(0, 16) : updatedAt;
    }

    public async Task RefreshAsync()
    {
        if (Host == null || _busy) return;
        if (!AppServices.Kernel.IsRunning) { TxtSubsStatus.Text = "内核未运行，无法读取订阅源。"; return; }
        try
        {
            _providers = await AppServices.Api.GetProxyProvidersAsync();
            RenderProviders();
        }
        catch (Exception ex) { TxtSubsStatus.Text = "读取订阅源失败：" + ex.Message; }
    }

    private void RenderProviders()
    {
        var providers = _providers;
        ProviderPanel.Children.Clear();
        if (providers.Count == 0)
        {
            TxtSubsStatus.Text = "还没有订阅源。点击右上角「＋ 添加订阅」导入机场 Clash 订阅链接或本地 Clash 配置文件。";
        }
        else
        {
            int totalNodes = providers.Sum(p => p.ProxyCount);
            long totalRemain = providers.Where(p => p.HasQuota).Sum(p => p.Remaining);
            int expiring = providers.Count(p => p.Expire > 0 && p.Expire * 1000L > DateTimeOffset.Now.ToUnixTimeMilliseconds() && (DateTimeOffset.FromUnixTimeSeconds(p.Expire) - DateTimeOffset.Now).TotalDays <= 7);
            TxtSubsStatus.Text = $"共 {providers.Count} 个订阅源 · {totalNodes} 个节点 · 合计剩余 {AppPaths.FormatGb(totalRemain)}" + (expiring > 0 ? $" · {expiring} 个订阅 7 天内到期" : "") + $" · 刷新于 {DateTime.Now:HH:mm:ss}";
        }
        foreach (var p in providers) AddProviderCard(p);
    }

    private void AddProviderCard(ProviderInfo p)
    {
        string cachePath = Path.Combine(AppPaths.ProviderDir, p.Name);
        string cacheInfo = "无本地缓存";
        if (File.Exists(cachePath)) { var fi = new FileInfo(cachePath); cacheInfo = $"缓存 {AppPaths.FormatBytes(fi.Length)} · {fi.LastWriteTime:MM-dd HH:mm}"; }
        string vehicle = string.IsNullOrEmpty(p.VehicleType) ? "HTTP" : p.VehicleType.ToUpperInvariant();

        string expiryMain, expirySub; Brush expiryBrush;
        if (p.Expire <= 0) { expiryMain = "未提供到期时间"; expirySub = "订阅未返回到期信息"; expiryBrush = Res("TextMutedBrush"); }
        else
        {
            var dt = DateTimeOffset.FromUnixTimeSeconds(p.Expire).LocalDateTime;
            expiryMain = dt.ToString("yyyy-MM-dd HH:mm");
            var left = dt - DateTime.Now;
            if (left.TotalSeconds <= 0) { expirySub = "已过期"; expiryBrush = Res("RedBrush"); }
            else if (left.TotalDays <= 7) { expirySub = $"仅剩 {Math.Ceiling(left.TotalDays)} 天"; expiryBrush = Res("OrangeBrush"); }
            else { expirySub = $"剩余 {Math.Ceiling(left.TotalDays)} 天"; expiryBrush = Res("GreenBrush"); }
        }

        string usedText = p.HasQuota ? AppPaths.FormatGb(p.Used) : (p.Used > 0 ? AppPaths.FormatGb(p.Used) : "—");
        string remainText = p.HasQuota ? AppPaths.FormatGb(p.Remaining) : "未提供配额";
        string totalText = p.HasQuota ? AppPaths.FormatGb(p.Total) : "未提供总量";
        double usedPct = p.HasQuota ? Math.Clamp(p.Used * 100.0 / p.Total, 0, 100) : 0;

        var card = new Border { CornerRadius = new CornerRadius(10), BorderBrush = Res("InputBorderBrush"), BorderThickness = new Thickness(1), Background = Res("CardBgBrush"), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 0, 0, 10) };
        var root = new StackPanel();

        // 第一行：名称/徽标 + 操作按钮
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock { Text = p.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        titleRow.Children.Add(Pill(vehicle + " 订阅", Res("PillBgBrush"), Res("PillTextBrush"), 9));
        titleRow.Children.Add(Pill(expiryMain + " · " + expirySub, Res("PillGreenBgBrush"), expiryBrush, 7));
        Grid.SetColumn(titleRow, 0); top.Children.Add(titleRow);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool expanded = _expanded.Contains(p.Name);
        var btnNodes = SmallButton(expanded ? $"收起节点 ({p.ProxyCount})" : $"查看节点 ({p.ProxyCount})");
        btnNodes.Click += (_, _) => { if (expanded) _expanded.Remove(p.Name); else _expanded.Add(p.Name); RenderProviders(); };
        actions.Children.Add(btnNodes);
        var btnEdit = SmallButton("编辑"); btnEdit.Margin = new Thickness(6, 0, 0, 0);
        string pname = p.Name;
        btnEdit.Click += async (_, _) => await EditProviderAsync(pname);
        actions.Children.Add(btnEdit);
        var btnDel = SmallButton("删除"); btnDel.Margin = new Thickness(6, 0, 0, 0); btnDel.Foreground = Res("RedBrush");
        btnDel.Click += async (_, _) => await DeleteProviderAsync(pname);
        actions.Children.Add(btnDel);
        var btnHealth = SmallButton("测速"); btnHealth.Margin = new Thickness(6, 0, 0, 0);
        btnHealth.Click += async (_, _) => await HealthCheckAsync(pname, btnHealth);
        actions.Children.Add(btnHealth);
        var btn = SmallButton("立即更新"); btn.Margin = new Thickness(6, 0, 0, 0);
        btn.Click += async (_, _) => await UpdateOneAsync(pname, btn);
        actions.Children.Add(btn);
        Grid.SetColumn(actions, 1); top.Children.Add(actions);
        root.Children.Add(top);

        // 第二行：四格指标
        var stats = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        for (int i = 0; i < 4; i++) stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stats.Children.Add(StatBlock(0, "已用流量", usedText, $"上传 {AppPaths.FormatGb(p.Upload)} · 下载 {AppPaths.FormatGb(p.Download)}", Res("TextPrimaryBrush")));
        stats.Children.Add(StatBlock(1, "剩余流量", remainText, p.HasQuota ? $"已用 {usedPct:0.0}%" : "订阅未返回配额", p.HasQuota ? (p.Remaining <= 10L * 1073741824L ? Res("RedBrush") : Res("GreenBrush")) : Res("TextMutedBrush")));
        stats.Children.Add(StatBlock(2, "总流量", totalText, p.HasQuota ? "套餐总额度" : "—", Res("TextPrimaryBrush")));
        stats.Children.Add(StatBlock(3, "到期时间", expiryMain, expirySub, expiryBrush));
        root.Children.Add(stats);

        if (p.HasQuota)
        {
            var progressRow = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bar = new ProgressBar { Style = St("ThinProgress"), Minimum = 0, Maximum = 100, Value = usedPct, Height = 7, VerticalAlignment = VerticalAlignment.Center, Foreground = usedPct >= 95 ? Res("RedBrush") : usedPct >= 80 ? Res("OrangeBrush") : Res("BarFillBrush") };
            progressRow.Children.Add(bar);
            var pct = new TextBlock { Text = $"已用 {usedPct:0.0}%", FontSize = 10.5, Foreground = Res("TextMutedBrush"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pct, 1); progressRow.Children.Add(pct);
            root.Children.Add(progressRow);
        }

        root.Children.Add(new TextBlock { Text = $"{p.ProxyCount} 个节点　·　订阅内更新时间 {FormatTime(p.UpdatedAt)}　·　{cacheInfo}　·　proxy_provider\\{(p.VehicleType.Equals("File", StringComparison.OrdinalIgnoreCase) ? p.Name + ".yaml" : p.Name)}", FontSize = 10.5, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        // 展开后的节点列表（在应用内查看订阅里的节点，不依赖面板）
        if (expanded)
        {
            var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            head.Children.Add(ColLabel("节点（来自该订阅）", 0));
            var hType = ColLabel("协议", 1); head.Children.Add(hType);
            var hDelay = ColLabel("延迟", 2); hDelay.HorizontalAlignment = HorizontalAlignment.Right; head.Children.Add(hDelay);
            list.Children.Add(head);

            var proxyMap = Host?.LatestProxies ?? new Dictionary<string, ProxyInfo>();
            var names = p.ProxyNames.Count > 0 ? p.ProxyNames : proxyMap.Keys.Where(k => k.StartsWith("[" + p.Name + "]", StringComparison.Ordinal)).ToList();
            var nodesPanel = new StackPanel();
            foreach (var rawName in names)
            {
                proxyMap.TryGetValue(rawName, out var pi);
                string title = Regex.Replace(rawName, @"^\[[^\]]+\]\s*", "");
                int delay = pi?.Delay ?? 0;
                var row = new Border { BorderBrush = Res("RowBorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 5, 2, 5) };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                g.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = Res("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var type = new TextBlock { Text = pi?.Type ?? "节点", FontSize = 11, Foreground = Res("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(type, 1); g.Children.Add(type);
                var dl = new TextBlock { Text = delay > 0 ? delay + " ms" : "未测", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = delay > 0 ? Res("AccentTextBrush") : Res("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right }; Grid.SetColumn(dl, 2); g.Children.Add(dl);
                row.Child = g; nodesPanel.Children.Add(row);
            }
            if (names.Count == 0) nodesPanel.Children.Add(new TextBlock { Text = "该订阅暂无节点，请点击「立即更新」或在编辑里检查链接。", FontSize = 12, Foreground = Res("TextMutedBrush"), Margin = new Thickness(2, 6, 0, 6) });
            var sv = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = nodesPanel };
            list.Children.Add(sv);
            if (p.ProxyNames.Count > names.Count) list.Children.Add(new TextBlock { Text = $"共 {names.Count} 个节点", FontSize = 10.5, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 4, 0, 0) });
            root.Children.Add(list);
        }

        card.Child = root;
        ProviderPanel.Children.Add(card);
    }

    private static Border Pill(string text, Brush bg, Brush fg, double leftMargin) => new Border
    {
        Background = bg, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(leftMargin, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = fg }
    };

    private static TextBlock ColLabel(string text, int col)
    {
        var tb = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextMutedBrush") };
        Grid.SetColumn(tb, col);
        return tb;
    }

    private static Button SmallButton(string text) => new Button { Content = text, Style = St("GhostButton"), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };

    private static StackPanel StatBlock(int col, string label, string value, string sub, Brush valueBrush)
    {
        var sp = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 14, 0, 0, 0) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = Res("TextMutedBrush") });
        sp.Children.Add(new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = valueBrush, Margin = new Thickness(0, 2, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 10.5, Foreground = Res("TextMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(sp, col);
        return sp;
    }

    // ---------------- 添加 / 编辑 / 删除 / 健康检查 ----------------

    private async void OnAddSubscriptionClick(object sender, RoutedEventArgs e)
    {
        if (Host == null || _busy) return;
        if (!AppServices.Kernel.IsRunning) { Host.ShowToast("内核未运行，无法添加订阅", 3000); return; }
        var dlg = new SubscriptionDialog(Host, "添加订阅", "", "", false, false) { Owner = Host };
        if (dlg.ShowDialog() != true) return;
        _busy = true;
        TxtSubsStatus.Text = "正在添加订阅…";
        try
        {
            await AppServices.Subs.AddAsync(dlg.SubName, dlg.Source, dlg.IsLocalFile, Status);
            _expanded.Add(dlg.SubName);
            await Host.OnKernelUpdatedAsync();
            Host.ShowToast($"订阅「{dlg.SubName}」已添加并加载，可在下方展开查看节点", 4000);
        }
        catch (Exception ex)
        {
            AppLog.Write("添加订阅失败: " + ex);
            TxtSubsStatus.Text = "添加失败：" + ex.Message;
            MessageBox.Show(Host, ex.Message, "添加订阅失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task EditProviderAsync(string name)
    {
        if (Host == null || _busy) return;
        var cfg = AppServices.Subs.GetConfigured().FirstOrDefault(c => c.Name == name);
        string initialSource = cfg == null ? "" : (cfg.Type.Equals("file", StringComparison.OrdinalIgnoreCase) ? Path.Combine(AppPaths.CoreDir, cfg.Path ?? "") : cfg.Url ?? "");
        bool local = cfg != null && cfg.Type.Equals("file", StringComparison.OrdinalIgnoreCase);
        var dlg = new SubscriptionDialog(Host, $"编辑订阅：{name}", name, initialSource, true, local) { Owner = Host };
        if (dlg.ShowDialog() != true) return;
        _busy = true; TxtSubsStatus.Text = $"正在更新订阅「{name}」…";
        try
        {
            await AppServices.Subs.UpdateAsync(name, dlg.Source, dlg.IsLocalFile, Status);
            await Host.OnKernelUpdatedAsync();
            Host.ShowToast($"订阅「{name}」已更新", 3200);
        }
        catch (Exception ex)
        {
            AppLog.Write("编辑订阅失败: " + ex);
            TxtSubsStatus.Text = "编辑失败：" + ex.Message;
            MessageBox.Show(Host, ex.Message, "编辑订阅失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task DeleteProviderAsync(string name)
    {
        if (Host == null || _busy) return;
        var p = _providers.FirstOrDefault(x => x.Name == name);
        var r = MessageBox.Show(Host, $"确定删除订阅「{name}」吗？\n\n将从 config.yaml 移除该订阅源、[名称] 前缀的节点、自动创建的「订阅·{name}」分组与对应权重，并删除本地缓存文件；其他订阅不受影响。", "删除订阅", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r != MessageBoxResult.Yes) return;
        _busy = true; TxtSubsStatus.Text = $"正在删除订阅「{name}」…";
        try
        {
            await AppServices.Subs.DeleteAsync(name, Status);
            _expanded.Remove(name);
            await Host.OnKernelUpdatedAsync();
            Host.ShowToast($"订阅「{name}」已删除", 3200);
        }
        catch (Exception ex)
        {
            AppLog.Write("删除订阅失败: " + ex);
            TxtSubsStatus.Text = "删除失败：" + ex.Message;
            MessageBox.Show(Host, ex.Message, "删除订阅失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task HealthCheckAsync(string name, Button btn)
    {
        if (Host == null || _busy) return;
        _busy = true; if (btn != null) btn.IsEnabled = false;
        TxtSubsStatus.Text = $"正在测速订阅「{name}」的全部节点…（最多约 8 秒）";
        try
        {
            await AppServices.Subs.HealthCheckAsync(name, AppServices.Settings.Current.TestUrl);
            await Task.Delay(1300);
            await Host.OnKernelUpdatedAsync();
            Host.ShowToast($"订阅「{name}」测速完成，延迟已刷新", 3200);
        }
        catch (Exception ex)
        {
            AppLog.Write("订阅测速失败: " + ex.Message);
            TxtSubsStatus.Text = "测速失败：" + ex.Message;
            Host.ShowToast("测速失败：" + ex.Message, 4000);
        }
        finally { _busy = false; if (btn != null) btn.IsEnabled = true; await RefreshAsync(); }
    }

    // ---------------- 更新 ----------------

    private async Task<bool> UpdateOneAsync(string name, Button btn = null)
    {
        if (_busy) return false;
        _busy = true;
        if (btn != null) btn.IsEnabled = false;
        TxtSubsStatus.Text = $"正在更新订阅「{name}」…";
        try
        {
            await AppServices.Api.UpdateProxyProviderAsync(name);
            await Task.Delay(900);
            AppLog.Write("订阅更新成功: " + name);
            _busy = false;
            if (Host != null) await Host.RefreshLiveAsync();
            await RefreshAsync();
            Host?.ShowToast($"订阅「{name}」已更新");
            return true;
        }
        catch (Exception ex)
        {
            TxtSubsStatus.Text = $"订阅「{name}」更新失败：{ex.Message}";
            AppLog.Write("订阅更新失败: " + name + " " + ex);
            Host?.ShowToast($"订阅「{name}」更新失败", 4000);
            return false;
        }
        finally
        {
            _busy = false;
            if (btn != null) btn.IsEnabled = true;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    private async void OnUpdateAllClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !AppServices.Kernel.IsRunning) return;
        BtnUpdateAll.IsEnabled = false;
        try
        {
            List<ProviderInfo> providers;
            try { providers = await AppServices.Api.GetProxyProvidersAsync(); }
            catch (Exception ex) { TxtSubsStatus.Text = "读取订阅源失败：" + ex.Message; return; }
            int ok = 0, fail = 0;
            foreach (var p in providers)
            {
                bool r = await UpdateOneAsync(p.Name);
                if (r) ok++; else fail++;
            }
            TxtSubsStatus.Text = fail == 0 ? $"全部更新完成：{ok} 个订阅源已刷新 · {DateTime.Now:HH:mm:ss}" : $"更新结束：成功 {ok} 个，失败 {fail} 个";
        }
        finally { BtnUpdateAll.IsEnabled = true; }
    }

    public void OnThemeChanged() { }
}
