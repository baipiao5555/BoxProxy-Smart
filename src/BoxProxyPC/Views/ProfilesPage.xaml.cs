using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public partial class ProfilesPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _busy;
    public ProfilesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }
    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;

    public async Task RefreshAsync()
    {
        if (Host == null || _busy) return;
        var list = AppServices.Profiles.List();
        ProfilePanel.Children.Clear();
        TxtProfileStatus.Text = list.Count == 0
            ? "还没有配置档。点右上角「＋ 新建配置档（保存当前）」把当前整套配置保存为一个命名快照。之后可以继续改权重/加订阅，再保存第二个配置档并在两者间切换。"
            : $"共 {list.Count} 个配置档；当前配置档：{(list.FirstOrDefault(p => p.IsActive)?.Name ?? "未标记（当前配置尚未保存/已修改）")}。切换配置档会停止并重启 Smart 内核。";
        foreach (var p in list) AddCard(p);
        await Task.CompletedTask;
    }

    private void AddCard(ProfileInfo p)
    {
        string pname = p.Name;
        var card = new Border { CornerRadius = new CornerRadius(10), BorderBrush = p.IsActive ? Res("AccentBrush") : Res("InputBorderBrush"), BorderThickness = new Thickness(p.IsActive ? 1.5 : 1), Background = Res("CardBgBrush"), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 0, 0, 10) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = p.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (p.IsActive) titleRow.Children.Add(new Border { Background = Res("PillGreenBgBrush"), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "当前配置档", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Res("PillGreenTextBrush") } });
        left.Children.Add(titleRow);
        left.Children.Add(new TextBlock { Text = $"保存于 {p.SavedAt:yyyy-MM-dd HH:mm:ss}　·　{AppPaths.FormatBytes(p.Size)}　·　含配置/订阅缓存/自定义规则/设置", FontSize = 11, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 4, 0, 0) });
        Grid.SetColumn(left, 0); grid.Children.Add(left);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var btnApply = SmallButton(p.IsActive ? "重新应用" : "应用此配置档"); btnApply.Click += async (_, _) => await ApplyAsync(pname); actions.Children.Add(btnApply);
        var btnUpdate = SmallButton("用当前配置覆盖保存"); btnUpdate.Margin = new Thickness(6, 0, 0, 0); btnUpdate.Click += async (_, _) => await OverwriteAsync(pname); actions.Children.Add(btnUpdate);
        var btnDel = SmallButton("删除"); btnDel.Margin = new Thickness(6, 0, 0, 0); btnDel.Foreground = Res("RedBrush"); btnDel.Click += async (_, _) => await DeleteAsync(pname); actions.Children.Add(btnDel);
        Grid.SetColumn(actions, 1); grid.Children.Add(actions);
        card.Child = grid;
        ProfilePanel.Children.Add(card);
    }

    private static Button SmallButton(string text) => new Button { Content = text, Style = St("GhostButton"), Padding = new Thickness(11, 5, 11, 5), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        if (Host == null || _busy) return;
        var dlg = new TextInputDialog(Host, "新建配置档", "给当前整套配置起个名字（之后可继续修改再保存为其它配置档）：", "", "例如：主用-樱京云、备用机场、测试权重方案；只允许中英文/数字/空格/._-，最长 30 字") { Owner = Host };
        if (dlg.ShowDialog() != true) return;
        await SaveAsync(dlg.Value);
    }

    private async Task SaveAsync(string name)
    {
        _busy = true; TxtProfileStatus.Text = $"正在保存配置档「{name}」…（会短暂重启内核以保证 cache.db 一致）";
        try
        {
            await AppServices.Profiles.SaveCurrentAsync(name);
            await Host.RefreshLiveAsync();
            Host.ShowToast($"配置档「{name}」已保存", 3200);
        }
        catch (Exception ex)
        {
            AppLog.Write("保存配置档失败: " + ex);
            TxtProfileStatus.Text = "保存失败：" + ex.Message;
            MessageBox.Show(Host, ex.Message, "保存配置档失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task OverwriteAsync(string name)
    {
        if (Host == null || _busy) return;
        if (MessageBox.Show(Host, $"将用当前配置覆盖配置档「{name}」？\n\n当前 config.yaml、订阅缓存、自定义规则、设置会保存进该配置档；其他配置档不受影响。", "覆盖保存配置档", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await SaveAsync(name);
    }

    private async Task ApplyAsync(string name)
    {
        if (Host == null || _busy) return;
        if (MessageBox.Show(Host, $"切换到配置档「{name}」？\n\n会停止内核 → 恢复该配置档的 config.yaml / 订阅缓存 / 自定义规则 / 设置 → 重启内核并校验「智能选择」策略组；恢复前自动生成安全快照，失败自动回滚。\n\n当前未保存的修改请先「用当前配置覆盖保存」。", "应用配置档", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _busy = true; TxtProfileStatus.Text = $"正在切换到配置档「{name}」…（必要时会自动回滚）";
        try
        {
            await AppServices.Profiles.ApplyAsync(name);
            await Host.OnAfterRestoreAsync();
            await Host.RefreshLiveAsync();
            Host.ShowToast($"已切换到配置档「{name}」", 3500);
        }
        catch (Exception ex)
        {
            AppLog.Write("应用配置档失败: " + ex);
            TxtProfileStatus.Text = "切换失败：" + ex.Message;
            MessageBox.Show(Host, ex.Message, "切换配置档失败", MessageBoxButton.OK, MessageBoxImage.Error);
            try { await Host.OnAfterRestoreAsync(); } catch { }
        }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task DeleteAsync(string name)
    {
        if (Host == null || _busy) return;
        if (MessageBox.Show(Host, $"删除配置档「{name}」？此操作只删除 data\\profiles\\{name}.zip，不影响当前正在使用的配置。", "删除配置档", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { AppServices.Profiles.Delete(name); Host.ShowToast($"配置档「{name}」已删除", 2800); }
        catch (Exception ex) { Host.ShowToast("删除失败：" + ex.Message, 3500); }
        await RefreshAsync();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = RefreshAsync();
    public void OnThemeChanged() { }
}
