using System.Windows;
using System.Windows.Input;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public enum CloseChoice { Cancel, MinimizeToTray, ExitApp }

/// <summary>点击标题栏 × 后的选择框（v1.4.1）：浅色用方案 A（Fluent 卡片选择），深色用方案 B（Mica 深色居中）。</summary>
public partial class CloseChoiceDialog : Window
{
    public CloseChoice Choice { get; private set; } = CloseChoice.Cancel;
    public bool Remember { get; private set; }

    public CloseChoiceDialog(Window owner, bool preferMinimize)
    {
        InitializeComponent();
        Owner = owner;
        bool dark = ThemeManager.IsDark;
        PanelLight.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
        PanelDark.Visibility = dark ? Visibility.Visible : Visibility.Collapsed;
        Width = (dark ? 470 : 590) + 52; // 两侧各 26 阴影留白
        BtnMinLight.IsDefault = !dark;
        BtnMinDark.IsDefault = dark;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Choice = CloseChoice.Cancel; DialogResult = false; }
        };
    }

    private bool IsRemembered => (PanelDark.Visibility == Visibility.Visible ? ChkRememberDark.IsChecked == true : ChkRememberLight.IsChecked == true);

    private void OnMinClick(object sender, RoutedEventArgs e) { Remember = IsRemembered; Choice = CloseChoice.MinimizeToTray; DialogResult = true; }
    private void OnExitClick(object sender, RoutedEventArgs e) { Remember = IsRemembered; Choice = CloseChoice.ExitApp; DialogResult = true; }
    private void OnCancelClick(object sender, RoutedEventArgs e) { Choice = CloseChoice.Cancel; DialogResult = false; }
    private void OnRememberClick(object sender, RoutedEventArgs e) { Remember = IsRemembered; }
}
