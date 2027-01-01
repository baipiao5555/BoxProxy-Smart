using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public class SmartRowVm
{
    public string Title { get; set; } = "";
    public string ProviderWeight { get; set; } = "";
    public string DelayText { get; set; } = "";
    public string TestTime { get; set; } = "";
    public string StateText { get; set; } = "";
    public Brush DelayBrush { get; set; }
    public Brush StateBrush { get; set; }
    public Visibility CurrentVisibility { get; set; } = Visibility.Collapsed;
}

public partial class SmartPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }

    private class EditorRow
    {
        public WeightItem Item;
        public TextBox Box;
        public ProgressBar Bar;
        public TextBlock Hint;
    }

    private readonly List<EditorRow> _rows = new();
    private bool _editorLoaded;
    private bool _updating;

    public SmartPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;

    private void LoadEditor()
    {
        try
        {
            var weights = ConfigService.ReadWeights();
            WeightEditorPanel.Children.Clear();
            _rows.Clear();
            _updating = true;
            foreach (var w in weights) BuildRow(w);
            _updating = false;
            _editorLoaded = true;
            TxtWeightStatus.Text = "已读取当前权重；修改后点击「保存权重并重启内核」生效。";
        }
        catch (Exception ex)
        {
            TxtWeightStatus.Text = "读取权重失败：" + ex.Message;
        }
    }

    private void BuildRow(WeightItem w)
    {
        var grid = new Grid { Height = 38, Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var name = new TextBlock { Text = w.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0); grid.Children.Add(name);

        var box = new TextBox { Text = w.Factor.ToString("0.0#", CultureInfo.InvariantCulture), Style = St("AppTextBox"), Width = 58, Height = 28, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(box, 1); grid.Children.Add(box);

        var x = new TextBlock { Text = "×", FontSize = 12.5, Foreground = Res("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(x, 2); grid.Children.Add(x);

        var minus = new Button { Content = "−", Style = St("GhostButton"), Padding = new Thickness(0), Width = 28, Height = 26, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(minus, 3); grid.Children.Add(minus);
        var plus = new Button { Content = "+", Style = St("GhostButton"), Padding = new Thickness(0), Width = 28, Height = 26, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(plus, 4); grid.Children.Add(plus);

        var bar = new ProgressBar { Style = St("ThinProgress"), Minimum = 0, Maximum = 5, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        Grid.SetColumn(bar, 5); grid.Children.Add(bar);

        var hint = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hint, 6); grid.Children.Add(hint);

        var row = new EditorRow { Item = w, Box = box, Bar = bar, Hint = hint };
        _rows.Add(row);
        box.TextChanged += (_, _) => { if (!_updating) UpdateRowVisual(row); };
        minus.Click += (_, _) => StepRow(row, -0.1);
        plus.Click += (_, _) => StepRow(row, 0.1);
        UpdateRowVisual(row);
        WeightEditorPanel.Children.Add(grid);
    }

    private static bool TryParse(TextBox box, out double value)
    {
        string t = (box.Text ?? "").Trim().Replace('×', ' ').Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    private void StepRow(EditorRow row, double delta)
    {
        double cur = TryParse(row.Box, out double v) && v >= 0.1 && v <= 5.0 ? v : row.Item.Factor;
        double next = Math.Clamp(Math.Round(cur + delta, 1), 0.1, 5.0);
        row.Box.Text = next.ToString("0.0#", CultureInfo.InvariantCulture);
        UpdateRowVisual(row);
    }

    private void UpdateRowVisual(EditorRow row)
    {
        if (TryParse(row.Box, out double f) && f >= 0.1 && f <= 5.0)
        {
            row.Box.Foreground = Res("TextPrimaryBrush");
            row.Bar.Value = f;
            row.Bar.SetResourceReference(ProgressBar.ForegroundProperty, f <= 0.8 ? "BarDimBrush" : "BarFillBrush");
            row.Hint.Text = f >= 1.2 ? "加权 · 同等质量优先" : f <= 0.8 ? "降权 · 同等质量让位" : "标准权重";
            row.Hint.Foreground = f >= 1.2 ? Res("GreenBrush") : f <= 0.8 ? Res("TextMutedBrush") : Res("TextSecondaryBrush");
        }
        else
        {
            row.Box.Foreground = Res("RedBrush");
            row.Bar.Value = 0;
            row.Hint.Text = "请输入 0.1 – 5.0 之间的数字";
            row.Hint.Foreground = Res("RedBrush");
        }
    }

    private List<WeightItem> CollectValid()
    {
        var list = new List<WeightItem>();
        foreach (var row in _rows)
        {
            if (!TryParse(row.Box, out double f) || f < 0.1 || f > 5.0)
            {
                TxtWeightStatus.Text = $"「{row.Item.Name}」的权重无效：请输入 0.1 – 5.0 之间的数字。";
                return null;
            }
            list.Add(new WeightItem { Name = row.Item.Name, Factor = Math.Round(f, 2) });
        }
        if (list.Count == 0) { TxtWeightStatus.Text = "没有任何可保存的权重。"; return null; }
        return list;
    }

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        if (!_editorLoaded) LoadEditor();
        var proxies = Host.LatestProxies;
        if (proxies.TryGetValue("智能选择", out var smart))
        {
            TxtSmartSub.Text = $"智能选择 · 类型 {smart.Type} · 当前 {smart.Now} · 候选 {smart.All.Count} 个 · 权重总数 {_rows.Count}";
            var weights = new Dictionary<string, double>();
            foreach (var r in _rows) if (TryParse(r.Box, out double f) && f > 0 && f <= 5) weights[r.Item.Name] = f;

            Host.GetCurrentExit(proxies, Host.LatestConnections, out _, out string fullNode, out _, out _, out _, out _, out _);
            var list = new List<SmartRowVm>();
            foreach (var name in smart.All)
            {
                var m = Regex.Match(name, @"^\[([^\]]+)\]\s*(.*)$");
                string prov = m.Success ? m.Groups[1].Value : "";
                string title = m.Success ? m.Groups[2].Value : name;
                weights.TryGetValue(prov, out double factor);
                if (factor <= 0) factor = 1.0;
                int d = proxies.TryGetValue(name, out var pi) ? pi.Delay : 0;
                bool alive = pi == null || pi.Alive;
                list.Add(new SmartRowVm
                {
                    Title = title,
                    ProviderWeight = string.IsNullOrEmpty(prov) ? "—" : $"{prov} · {factor:0.00}×",
                    DelayText = d > 0 ? d + " ms" : "—",
                    TestTime = d > 0 ? "历史记录" : "—",
                    StateText = d > 0 ? "在线" : "未测",
                    DelayBrush = d > 0 ? Res("AccentTextBrush") : Res("TextMutedBrush"),
                    StateBrush = d > 0 ? Res("GreenBrush") : Res("TextMutedBrush"),
                    CurrentVisibility = !string.IsNullOrEmpty(fullNode) && fullNode == name ? Visibility.Visible : Visibility.Collapsed
                });
            }
            SmartCandidateItems.ItemsSource = list;
        }
        else
        {
            TxtSmartSub.Text = AppServices.Kernel.IsRunning ? "等待内核返回「智能选择」策略组…" : "内核未运行";
            SmartCandidateItems.ItemsSource = null;
        }
        await Task.CompletedTask;
    }

    private void OnReloadWeightsClick(object sender, RoutedEventArgs e) => LoadEditor();

    private void OnDefaultsClick(object sender, RoutedEventArgs e)
    {
        var def = new Dictionary<string, double> { ["樱京云"] = 1.5, ["赔钱"] = 1.0, ["三毛"] = 1.0, ["一元"] = 0.5, ["便宜机场"] = 0.5 };
        _updating = true;
        foreach (var row in _rows)
        {
            double v = def.TryGetValue(row.Item.Name, out double d) ? d : 1.0;
            row.Box.Text = v.ToString("0.0#", CultureInfo.InvariantCulture);
        }
        _updating = false;
        foreach (var row in _rows) UpdateRowVisual(row);
        TxtWeightStatus.Text = "已填入默认权重（尚未保存）；点击「保存权重并重启内核」后生效。";
    }

    private async void OnSaveWeightsClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        var items = CollectValid();
        if (items == null) return;
        BtnSaveWeights.IsEnabled = false;
        try
        {
            TxtWeightStatus.Text = "正在写入 config.yaml 并重启 Smart 内核…";
            bool ok = await Host.ReloadWeightsAndRestartAsync(items);
            if (ok)
            {
                TxtWeightStatus.Text = "已保存并重启内核，新的权重已生效：" + string.Join("  ", items.Select(i => $"{i.Name} {i.Factor:0.0#}×"));
                Host.ShowToast("Smart 权重已生效");
                _editorLoaded = false; // 重新读取文件校准显示
            }
            else
            {
                TxtWeightStatus.Text = "权重保存或内核重启失败，请查看「运行日志」或上方提示。";
            }
        }
        finally { BtnSaveWeights.IsEnabled = true; await RefreshAsync(); }
    }

    private async void OnGroupDelayClick(object sender, RoutedEventArgs e)
    {
        if (!AppServices.Kernel.IsRunning) { TxtDelayStatus.Text = "内核未运行"; return; }
        BtnGroupDelay.IsEnabled = false;
        TxtDelayStatus.Text = "正在测试整组延迟…（最长约 8 秒）";
        try
        {
            var res = await AppServices.Api.GetDelayAsync("智能选择", AppServices.Settings.Current.TestUrl, 5000, group: true);
            TxtDelayStatus.Text = res.Ok ? $"Smart 组延迟：{res.Delay} ms" : "测速失败：" + (string.IsNullOrEmpty(res.Error) ? "超时" : res.Error);
            Host?.ShowToast(TxtDelayStatus.Text);
        }
        finally { BtnGroupDelay.IsEnabled = true; }
    }

    public void OnThemeChanged()
    {
        _editorLoaded = false;
        LoadEditor();
    }
}
