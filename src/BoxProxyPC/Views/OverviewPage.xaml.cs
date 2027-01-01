using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public class WeightVm
{
    public string Name { get; set; } = "";
    public double Percent { get; set; }
    public string FactorText { get; set; } = "";
    public string TagText { get; set; } = "";
    public Brush BarBrush { get; set; }
    public Brush ValueBrush { get; set; }
    public Brush TagBg { get; set; }
    public Brush TagFg { get; set; }
}

public class CandidateVm
{
    public string Flag { get; set; } = "";
    public string Title { get; set; } = "";
    public string Meta { get; set; } = "";
    public string DelayText { get; set; } = "";
    public string StateText { get; set; } = "";
    public Brush DelayBrush { get; set; }
    public Brush FlagBg { get; set; }
    public Brush FlagFg { get; set; }
    public Visibility CurrentVisibility { get; set; } = Visibility.Collapsed;
}

public partial class OverviewPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _weightsLoaded;
    private DateTime _cfgWriteTime;
    private List<WeightItem> _weights = new();
    private Dictionary<string, ProxyInfo> _lastProxiesRef;
    private int _lastTrafficSeq = -1;
    private DateTime _lastChartAt = DateTime.MinValue;
    private bool _forceCandidates = true;

    public OverviewPage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => RedrawChart();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    public void ReloadWeights()
    {
        try
        {
            _weights = ConfigService.ReadWeights();
            _cfgWriteTime = File.GetLastWriteTimeUtc(AppPaths.ConfigPath);
            _weightsLoaded = true;
            var items = new List<WeightVm>();
            double max = Math.Max(1e-6, _weights.Max(w => w.Factor));
            bool dark = ThemeManager.IsDark;
            foreach (var w in _weights)
            {
                bool boost = w.Factor >= 1.2, dim = w.Factor <= 0.8;
                items.Add(new WeightVm
                {
                    Name = w.Name,
                    Percent = Math.Clamp(w.Factor / max * 100.0, 2, 100),
                    FactorText = w.Factor.ToString("0.00") + "×",
                    TagText = boost ? "加权" : dim ? "降权" : "标准",
                    BarBrush = dim ? Res("BarDimBrush") : Res("BarFillBrush"),
                    ValueBrush = dim ? Res("TextMutedBrush") : Res("AccentTextBrush"),
                    TagBg = boost ? Res("WtagBoostBgBrush") : Res("WtagBgBrush"),
                    TagFg = boost ? Res("WtagBoostTextBrush") : Res("WtagTextBrush")
                });
            }
            WeightItems.ItemsSource = items;
        }
        catch (Exception ex) { AppLog.Write("读取权重显示失败: " + ex.Message); }
    }

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        try
        {
            var wt = File.GetLastWriteTimeUtc(AppPaths.ConfigPath);
            if (!_weightsLoaded || wt != _cfgWriteTime) ReloadWeights();
        }
        catch { }

        var proxies = Host.LatestProxies;
        var conns = Host.LatestConnections;
        bool running = AppServices.Kernel.IsRunning && proxies.Count > 0;
        if (running)
        {
            Host.GetCurrentExit(proxies, conns, out string display, out string full, out string provider, out string chain, out string strategyNow, out string routeGroup, out string routeRule);
            TxtHeroChain.Text = chain + "　·　由 Smart 内核实时选路";
            // 出口 = 总模式；旁边分别显示 策略(总模式当前选择) / 路由(当前命中的入口分组，如 漏网之鱼)
            TxtCurrentNode.Text = "总模式";
            TxtCurrentFlag.Text = "总";
            TxtStrategyNow.Text = "策略 · " + (string.IsNullOrEmpty(strategyNow) ? "未选择" : strategyNow);
            TxtRoute.Text = "路由 · " + (string.IsNullOrEmpty(routeGroup) ? "待命中" : routeGroup);
            if (!string.IsNullOrEmpty(provider))
            {
                double factor = _weights.FirstOrDefault(w => w.Name == provider)?.Factor ?? 1.0;
                TxtCurrentProvider.Text = $"{provider} · {factor:0.00}×";
                ProviderChip.Visibility = Visibility.Visible;
            }
            else ProviderChip.Visibility = Visibility.Collapsed;

            int delay = 0;
            if (!string.IsNullOrEmpty(full) && proxies.TryGetValue(full, out var np) && np.Delay > 0) delay = np.Delay;
            else if (proxies.TryGetValue("智能选择", out var sp) && sp.Delay > 0) delay = sp.Delay;
            else if (proxies.TryGetValue("智能选择", out var sp2))
            {
                // 该承载节点暂无测速历史：先显示 Smart 候选中已测速的最低延迟，并异步请求一次该节点测速
                foreach (var n in sp2.All)
                    if (proxies.TryGetValue(n, out var cand) && cand.Delay > 0 && (delay == 0 || cand.Delay < delay)) delay = cand.Delay;
                if (!string.IsNullOrEmpty(full)) _ = Host.RequestNodeDelayAsync(full);
            }
            double factorCur = string.IsNullOrEmpty(provider) ? 0 : (_weights.FirstOrDefault(w => w.Name == provider)?.Factor ?? 1.0);
            bool hasNode = !string.IsNullOrEmpty(display) && display != "Smart 自动选择";
            string rulePart = string.IsNullOrEmpty(routeRule) ? "" : $"　·　规则 {routeRule}";
            TxtCurrentSub.Text = string.IsNullOrEmpty(full)
                ? (chain.Contains("智能选择") ? "Smart 自动选择中 · 暂无可用测速/活动连接" : "手动指定节点")
                : $"节点 {display}　·　权重 {factorCur:0.00}×　·　出口延迟 {(delay > 0 ? delay + " ms" : "测速中…")}　·　来源 {(string.IsNullOrEmpty(provider) ? "内置" : provider)}{rulePart}";
            HeroRing.CenterText = delay > 0 ? delay.ToString() : "--";
            HeroRing.Value = delay > 0 ? Math.Clamp(100 - delay / 12.0, 6, 100) : 0;
            HeroRing.SubText = "ms";
            TxtHeroDelay.Text = delay > 0 ? delay + " ms" : (string.IsNullOrEmpty(full) ? "-- ms" : "测速中…");
            TxtHeroConns.Text = conns.Items.Count.ToString();
            TxtHeroRoute.Text = chain.Contains("智能选择") ? "LightGBM 预测" : "跟随 总模式";
            TxtHeroUptime.Text = UptimeText();

            bool needCands = _forceCandidates || !ReferenceEquals(proxies, _lastProxiesRef);
            _lastProxiesRef = proxies; _forceCandidates = false;
            if (needCands && proxies.TryGetValue("智能选择", out var smart))
            {
                TxtCandidateCount.Text = $"{smart.All.Count} 个候选";
                var cvs = new List<CandidateVm>();
                foreach (var name in smart.All.Take(5))
                {
                    var m = Regex.Match(name, @"^\[([^\]]+)\]\s*(.*)$");
                    string prov = m.Success ? m.Groups[1].Value : "";
                    string title = m.Success ? m.Groups[2].Value : name;
                    double f = _weights.FirstOrDefault(w => w.Name == prov)?.Factor ?? 1.0;
                    int d = proxies.TryGetValue(name, out var pi) ? pi.Delay : 0;
                    bool isCur = !string.IsNullOrEmpty(full) && full == name;
                    cvs.Add(new CandidateVm
                    {
                        Flag = string.IsNullOrEmpty(prov) ? (title.Length > 0 ? title.Substring(0, 1) : "N") : prov.Substring(0, 1),
                        Title = title,
                        Meta = string.IsNullOrEmpty(prov) ? "智能选择 · 候选" : $"{prov} · 权重 {f:0.00}×",
                        DelayText = d > 0 ? d + " ms" : "未测",
                        StateText = d > 0 ? "最近测速" : "待测速",
                        DelayBrush = d > 0 ? Res("AccentTextBrush") : Res("TextMutedBrush"),
                        FlagBg = Res("FlagBgBrush"), FlagFg = Res("FlagTextBrush"),
                        CurrentVisibility = isCur ? Visibility.Visible : Visibility.Collapsed
                    });
                }
                CandidateItems.ItemsSource = cvs;
            }
            else if (needCands)
            {
                TxtCandidateCount.Text = "-- 个候选";
                CandidateItems.ItemsSource = null;
            }

            string mode = Host.LatestMode == "rule" ? "规则模式" : Host.LatestMode == "global" ? "全局模式" : "直连模式";
            TxtRuntimeRules.Text = $"{mode} · {Host.LatestRuleCount} 条 · 规则集 {Host.LatestRuleProviderCount}";
            string kver = AppServices.Kernel.KernelVersion;
            TxtRuntimeKernel.Text = "mihomo " + (string.IsNullOrEmpty(kver) ? "alpha-smart" : kver);
            TxtRuntimeMemRun.Text = $"{AppPaths.FormatBytes(Host.LatestMemory)} · {UptimeText()}";
        }
        else
        {
            TxtHeroChain.Text = "总模式 → 智能选择 · 等待内核";
            TxtCurrentNode.Text = "总模式";
            TxtCurrentFlag.Text = "总";
            TxtStrategyNow.Text = "策略 · --";
            TxtRoute.Text = "路由 · --";
            ProviderChip.Visibility = Visibility.Collapsed;
            TxtCurrentSub.Text = string.IsNullOrEmpty(Host.LastStartupError) ? "等待 Smart 内核启动…" : Host.LastStartupError;
            HeroRing.CenterText = "--"; HeroRing.Value = 0; HeroRing.SubText = "ms";
            TxtHeroDelay.Text = "-- ms"; TxtHeroConns.Text = "0"; TxtHeroRoute.Text = "--"; TxtHeroUptime.Text = "--:--:--";
            TxtCandidateCount.Text = "-- 个候选"; CandidateItems.ItemsSource = null;
            TxtRuntimeRules.Text = "规则模式 · -- 条 · 规则集 --";
            TxtRuntimeKernel.Text = "mihomo alpha-smart";
            TxtRuntimeMemRun.Text = "-- · --:--:--";
        }

        bool proxyOn = AppServices.SysProxy.IsEnabledByUs();
        TxtTileProxyState.Text = proxyOn ? "已开" : "已关";
        TxtTileProxy.Text = "系统代理";
        TxtTileTunState.Text = Host.TunEnabled ? "已开" : "已关";
        TxtTileLanState.Text = AppServices.Settings.Current.AllowLan ? "已开" : "已关";
        TxtTilePanelState.Text = running ? "在线" : "--";

        TxtDownSpeed.Text = AppPaths.FormatSpeed(Host.LastDownSpeed);
        TxtUpSpeed.Text = AppPaths.FormatSpeed(Host.LastUpSpeed);
        TxtOvActive.Text = Host.ActiveConnections.ToString();
        TxtOvDown.Text = AppPaths.FormatBytes(Host.TotalDown);
        TxtOvUp.Text = AppPaths.FormatBytes(Host.TotalUp);
        if (Host.TrafficSequence != _lastTrafficSeq && (DateTime.Now - _lastChartAt).TotalMilliseconds >= 1700) RedrawChart();
        await Task.CompletedTask;
    }

    private string UptimeText()
    {
        if (!AppServices.Kernel.IsRunning || AppServices.Kernel.StartedAt == default) return "--:--:--";
        var t = DateTime.Now - AppServices.Kernel.StartedAt;
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    private void RedrawChart()
    {
        var canvas = TrafficCanvas;
        double w = canvas.ActualWidth, h = canvas.ActualHeight;
        canvas.Children.Clear();
        if (w < 20 || h < 20) return;

        var grid = Res("ChartGridBrush");
        for (int i = 1; i <= 3; i++)
        {
            double y = h * i / 4.0;
            canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1, IsHitTestVisible = false });
        }

        long[] down = null, up = null;
        Host?.SnapshotHistory(out down, out up);
        _lastTrafficSeq = Host?.TrafficSequence ?? 0;
        _lastChartAt = DateTime.Now;
        if (down == null || down.Length == 0) return;
        // 至少两个点才能画线
        if (down.Length == 1) { down = new[] { down[0], down[0] }; up = new[] { up[0], up[0] }; }
        double max = 4096;
        foreach (var v in down) max = Math.Max(max, v);
        foreach (var v in up) max = Math.Max(max, v);

        double X(int i, int n) => i * (w - 2) / (n - 1) + 1;
        double Y(long v) => h - 2 - Math.Min(1.0, v / max) * (h - 10);
        var downPts = new PointCollection();
        var upPts = new PointCollection();
        for (int i = 0; i < down.Length; i++) downPts.Add(new Point(X(i, down.Length), Y(down[i])));
        for (int i = 0; i < up.Length; i++) upPts.Add(new Point(X(i, up.Length), Y(up[i])));

        var fillBrush = Res("ChartFillBrush");
        var downFill = new Polygon { Points = new PointCollection(downPts) { new Point(w - 1, h), new Point(1, h) }, Fill = fillBrush, Opacity = 0.55, IsHitTestVisible = false };
        canvas.Children.Add(downFill);
        var upFill = new Polygon { Points = new PointCollection(upPts) { new Point(w - 1, h), new Point(1, h) }, Fill = Res("ChartLine2Brush"), Opacity = 0.10, IsHitTestVisible = false };
        canvas.Children.Add(upFill);
        canvas.Children.Add(new Polyline { Points = downPts, Stroke = Res("ChartLineBrush"), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
        canvas.Children.Add(new Polyline { Points = upPts, Stroke = Res("ChartLine2Brush"), StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
    }

    public void OnThemeChanged()
    {
        ReloadWeights();
        _forceCandidates = true;
        _lastTrafficSeq = -1;
        RedrawChart();
    }

    private void OnViewCandidatesClick(object sender, RoutedEventArgs e) => Host?.ShowPage("smart");
    private void OnViewConnsClick(object sender, RoutedEventArgs e) => Host?.ShowPage("conns");
}
