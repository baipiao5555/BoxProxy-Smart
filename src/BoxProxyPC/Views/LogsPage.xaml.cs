using System.Windows;
using System.Windows.Controls;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public partial class LogsPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _paused;

    public LogsPage()
    {
        InitializeComponent();
        LogStore.Added += OnLogAdded;
    }

    private void OnLogAdded(string line)
    {
        if (Host == null || !IsVisible) return;
        try
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_paused || Host == null) return;
                if (TxtLogBox.Text.Length > 400000) TxtLogBox.Text = LogStore.Dump();
                else
                {
                    if (TxtLogBox.Text.Length > 0) TxtLogBox.AppendText("\r\n");
                    TxtLogBox.AppendText(line);
                }
                TxtLogBox.ScrollToEnd();
            }));
        }
        catch { }
    }

    public async Task RefreshAsync()
    {
        if (_paused) return;
        TxtLogBox.Text = LogStore.Dump();
        TxtLogBox.ScrollToEnd();
        await Task.CompletedTask;
    }

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        BtnPause.Content = _paused ? "继续滚动" : "暂停滚动";
        if (!_paused) { TxtLogBox.Text = LogStore.Dump(); TxtLogBox.ScrollToEnd(); }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        LogStore.Clear();
        TxtLogBox.Clear();
    }

    public void OnThemeChanged() { }
}
