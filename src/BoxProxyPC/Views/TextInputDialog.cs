using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BoxProxyPC.Views;

/// <summary>通用单行文本输入对话框（用于配置档命名）。</summary>
public class TextInputDialog : Window
{
    private readonly TextBox _box;
    public string Value => (_box.Text ?? "").Trim();
    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;

    public TextInputDialog(Window owner, string title, string prompt, string initial, string placeholder = "")
    {
        Title = title; Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.ToolWindow; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        Width = 460; SizeToContent = SizeToContent.Height;
        Background = Res("WindowBgBrush"); Foreground = Res("TextPrimaryBrush");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = prompt, FontSize = 12, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 5, 0, 10), TextWrapping = TextWrapping.Wrap });
        _box = new TextBox { Style = St("AppTextBox"), Height = 32, Text = initial ?? "" };
        panel.Children.Add(_box);
        if (!string.IsNullOrEmpty(placeholder)) panel.Children.Add(new TextBlock { Text = placeholder, FontSize = 11, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 5, 0, 0) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "取消", Style = St("GhostButton"), IsCancel = true, MinWidth = 84 };
        cancel.Click += (_, _) => { DialogResult = false; };
        var ok = new Button { Content = "确定", Style = St("PrimaryButton"), IsDefault = true, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => { if (string.IsNullOrWhiteSpace(_box.Text)) { MessageBox.Show(this, "请输入内容。", title, MessageBoxButton.OK, MessageBoxImage.Warning); return; } DialogResult = true; };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        Content = new Border { Background = Res("WindowBgBrush"), Padding = new Thickness(20, 16, 20, 18), Child = panel };
    }
}
