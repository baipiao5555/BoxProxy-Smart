namespace BoxProxyPC.Views;

public interface IRefreshablePage
{
    MainWindow Host { get; set; }
    Task RefreshAsync();
    void OnThemeChanged();
}
