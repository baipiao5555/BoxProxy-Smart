using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public class GroupVm
{
    public string Name { get; set; } = "";
    public string Sub { get; set; } = "";
    public string Type { get; set; } = "";
    public string Now { get; set; } = "";
    public List<string> All { get; set; } = new();
}

public partial class NodesPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _loading;
    private GroupVm _currentGroup;
    private string _selectedName = "";
    private Dictionary<string, ProxyInfo> _proxies = new();

    public NodesPage()
    {
        InitializeComponent();
        CmbNodeSort.SelectedIndex = 0;
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;

    private static string TypeLabel(string type) => type switch
    {
        "Selector" => "手动选择", "URLTest" => "自动测速", "Fallback" => "故障转移",
        "LoadBalance" => "负载均衡", "Smart" => "智能选择", "Relay" => "链式代理", _ => type
    };

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        var proxies = Host.LatestProxies;
        if (proxies == null || proxies.Count == 0)
        {
            TxtGroupCount.Text = "等待内核数据…";
            return;
        }
        _proxies = proxies;
        var groups = proxies.Values
            .Where(p => p.IsGroup && !p.Hidden && p.Type != "Compatible" && p.Type != "Pass" && p.Type != "RejectDrop" && p.Type != "Relay" && p.Name != "GLOBAL")
            .OrderBy(p => p.Name == "总模式" ? 0 : p.Name == "智能选择" ? 1 : 2)
            .ThenByDescending(p => p.All.Count)
            .Select(p => new GroupVm
            {
                Name = p.Name, Type = p.Type, Now = p.Now, All = p.All,
                Sub = $"{TypeLabel(p.Type)} · {p.All.Count} 个节点" + (string.IsNullOrEmpty(p.Now) ? "" : $" · 当前 {Shorten(p.Now)}")
            }).ToList();
        TxtGroupCount.Text = $"共 {groups.Count} 个可用策略组";
        _loading = true;
        GroupList.ItemsSource = groups;
        var sel = groups.FirstOrDefault(g => g.Name == _selectedName) ?? groups.FirstOrDefault(g => g.Name == "总模式") ?? groups.FirstOrDefault();
        GroupList.SelectedItem = sel;
        _loading = false;
        if (sel != null)
        {
            _selectedName = sel.Name;
            SetGroup(sel);
        }
        await Task.CompletedTask;
    }

    public void OnThemeChanged() { if (_currentGroup != null) RebuildRows(); }

    private static string Shorten(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string t = Regex.Replace(s, @"^\[[^\]]+\]\s*", "");
        return t.Length > 22 ? t.Substring(0, 22) + "…" : t;
    }

    private void OnGroupSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Host == null) return;
        if (GroupList.SelectedItem is GroupVm g)
        {
            _selectedName = g.Name;
            SetGroup(g);
        }
    }

    private void SetGroup(GroupVm g)
    {
        _currentGroup = g;
        TxtGroupName.Text = g.Name;
        string extra = g.Type == "Smart" ? "　·　由 LightGBM 自动选路，不能手动指定" : g.Type == "Selector" ? "　·　可手动选用节点" : "　·　自动策略，不可手动指定";
        TxtGroupMeta.Text = $"{TypeLabel(g.Type)}（{g.Type}） · 当前 {Shorten(g.Now)} · {g.All.Count} 个节点{extra}";
        TxtGroupDelayStatus.Text = "";
        BtnTestGroup.IsEnabled = true;
        RebuildRows();
    }

    private void RebuildRows()
    {
        GroupNodePanel.Items.Clear();
        var g = _currentGroup;
        if (g == null) return;
        string filter = (TxtNodeSearch.Text ?? "").Trim();
        var favs = AppServices.Settings.Current.FavoriteNodes ?? new HashSet<string>();
        IEnumerable<string> ordered = g.All.Where(n => filter.Length == 0 || n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        int sort = CmbNodeSort?.SelectedIndex ?? 0;
        int DelayOf(string n) => _proxies.TryGetValue(n, out var pp) ? pp.Delay : 0;
        if (sort == 1) ordered = ordered.OrderBy(n => DelayOf(n) > 0 ? DelayOf(n) : int.MaxValue).ThenBy(n => n);
        else if (sort == 2) ordered = ordered.OrderByDescending(n => DelayOf(n));
        else if (sort == 3) ordered = ordered.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
        else if (sort == 4) ordered = ordered.OrderByDescending(n => favs.Contains(n));
        foreach (var name in ordered.ToList())
        {
            _proxies.TryGetValue(name, out var pi);
            bool isCurrent = name == g.Now;
            int d = pi?.Delay ?? 0;

            var row = new Border { BorderBrush = Res("RowBorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 6, 2, 6) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });

            var m = Regex.Match(name, @"^\[([^\]]+)\]\s*(.*)$");
            string prov = m.Success ? m.Groups[1].Value : "";
            string title = m.Success ? m.Groups[2].Value : name;
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            left.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(prov) ? $"内置 · {pi?.Type ?? "节点"}" : $"{prov} · {pi?.Type ?? "节点"}", FontSize = 10.5, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(left, 0); grid.Children.Add(left);

            var delay = new TextBlock { Text = d > 0 ? d + " ms" : "—", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = d > 0 ? Res("AccentTextBrush") : Res("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(delay, 1); grid.Children.Add(delay);

            bool fav = favs.Contains(name);
            var star = new Button { Content = fav ? "★" : "☆", Style = St("GhostButton"), Padding = new Thickness(0), Width = 28, Height = 26, FontSize = 14, Foreground = fav ? Res("OrangeBrush") : Res("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = fav ? "取消收藏该节点" : "收藏该节点（排序可按收藏优先）" };
            star.Click += (_, _) =>
            {
                var set = AppServices.Settings.Current.FavoriteNodes;
                if (!set.Add(name)) set.Remove(name);
                AppServices.Settings.Save();
                RebuildRows();
            };
            Grid.SetColumn(star, 2); grid.Children.Add(star);

            FrameworkElement action;
            if (g.Type == "Selector")
            {
                if (isCurrent)
                {
                    action = new Border { Background = Res("PillBgBrush"), CornerRadius = new CornerRadius(5), Padding = new Thickness(9, 4, 9, 4), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Child = new TextBlock { Text = "当前", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("PillTextBrush") } };
                }
                else
                {
                    var btn = new Button { Content = "选用", Style = St("GhostButton"), Padding = new Thickness(11, 4, 11, 4), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                    string gName = g.Name, nodeName = name;
                    btn.Click += async (_, _) =>
                    {
                        btn.IsEnabled = false;
                        try
                        {
                            await AppServices.Api.SelectProxyAsync(gName, nodeName);
                            Host?.ShowToast($"已切换：{gName} → {Shorten(nodeName)}");
                            if (Host != null) await Host.RefreshLiveAsync();
                        }
                        catch (Exception ex)
                        {
                            Host?.ShowToast("切换失败：" + ex.Message, 4500);
                            btn.IsEnabled = true;
                        }
                    };
                    action = btn;
                }
            }
            else
            {
                action = new TextBlock { Text = g.Type == "Smart" ? "自动" : "自动", FontSize = 11, Foreground = Res("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            }
            Grid.SetColumn(action, 3); grid.Children.Add(action);
            row.Child = grid;
            GroupNodePanel.Items.Add(row);
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (_currentGroup != null) RebuildRows(); }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e) { if (_currentGroup != null && IsLoaded) RebuildRows(); }

    private async void OnTestGroupClick(object sender, RoutedEventArgs e)
    {
        var g = _currentGroup;
        if (g == null || !AppServices.Kernel.IsRunning) return;
        BtnTestGroup.IsEnabled = false;
        TxtGroupDelayStatus.Text = "正在测试整组延迟…（最长约 8 秒）";
        try
        {
            var res = await AppServices.Api.GetDelayAsync(g.Name, AppServices.Settings.Current.TestUrl, 5000, group: true);
            TxtGroupDelayStatus.Text = res.Ok ? $"{g.Name} 组延迟：{res.Delay} ms" : "测速失败：" + (string.IsNullOrEmpty(res.Error) ? "超时" : res.Error);
            Host?.ShowToast(TxtGroupDelayStatus.Text);
            if (res.Ok && Host != null)
            {
                await Host.RefreshLiveAsync();
                if (CmbNodeSort.SelectedIndex == 0) CmbNodeSort.SelectedIndex = 1; // 测速后自动改为延迟从低到高排序
                else RebuildRows();
            }
        }
        finally { BtnTestGroup.IsEnabled = true; }
    }
}
