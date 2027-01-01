using System.Windows;
using System.Windows.Controls;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public class ConnRowVm
{
    public string Host { get; set; } = "";
    public string Meta { get; set; } = "";
    public string Rule { get; set; } = "";
    public string Chains { get; set; } = "";
    public string Duration { get; set; } = "";
    public string Traffic { get; set; } = "";
}

public partial class ConnectionsPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }

    public ConnectionsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        if (!AppServices.Kernel.IsRunning)
        {
            TxtConnSummary.Text = "内核未运行。";
            ConnItems.ItemsSource = null;
            TxtConnEmpty.Visibility = Visibility.Collapsed;
            return;
        }
        var snap = Host.LatestConnections;
        var rows = new List<ConnRowVm>();
        foreach (var c in snap.Items.Take(150))
        {
            string meta = $"{c.Network} · {c.Type}".Trim(' ', '·');
            if (!string.IsNullOrEmpty(c.DestIp)) meta += $" · {c.DestIp}" + (c.DestPort > 0 ? $":{c.DestPort}" : "");
            if (!string.IsNullOrEmpty(c.Process)) meta += $" · {System.IO.Path.GetFileName(c.Process)}";
            rows.Add(new ConnRowVm
            {
                Host = string.IsNullOrEmpty(c.Host) ? "(未知主机)" : c.Host,
                Meta = meta,
                Rule = string.IsNullOrEmpty(c.RulePayload) ? c.Rule : $"{c.Rule} {c.RulePayload}",
                Chains = string.IsNullOrEmpty(c.Chains) ? "—" : c.Chains,
                Duration = c.DurationText,
                Traffic = AppPaths.FormatBytes(c.Upload + c.Download)
            });
        }
        ConnItems.ItemsSource = rows;
        TxtConnEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtConnSummary.Text = $"共 {snap.Items.Count} 条活动连接" + (snap.Items.Count > 150 ? "（显示前 150 条）" : "") + $" · 累计下载 {AppPaths.FormatBytes(snap.DownloadTotal)} · 累计上传 {AppPaths.FormatBytes(snap.UploadTotal)}";
        await Task.CompletedTask;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) { if (Host != null) await Host.RefreshLiveAsync(); }

    private async void OnCloseAllClick(object sender, RoutedEventArgs e)
    {
        if (Host == null || !AppServices.Kernel.IsRunning) return;
        if (MessageBox.Show("确定关闭全部活动连接？", "BoxProxy Smart", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            await AppServices.Api.CloseAllConnectionsAsync();
            Host.ShowToast("已关闭全部活动连接");
            await Host.RefreshLiveAsync();
        }
        catch (Exception ex) { Host.ShowToast("关闭连接失败：" + ex.Message, 4500); }
    }

    public void OnThemeChanged() { }
}
