using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BoxProxyPC.Views;

/// <summary>添加/编辑订阅对话框：机场 Clash 订阅链接、clash:// 一键导入链接，或本地 Clash YAML 配置文件。</summary>
public class SubscriptionDialog : Window
{
    private readonly TextBox _name;
    private readonly TextBox _source;
    private readonly TextBlock _typeHint;
    public bool IsLocalFile { get; private set; }

    public string SubName => (_name.Text ?? "").Trim();
    public string Source => (_source.Text ?? "").Trim();

    private static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    private static Style St(string key) => Application.Current?.TryFindResource(key) as Style;

    public SubscriptionDialog(Window owner, string title, string initialName, string initialSource, bool isEdit, bool initialLocal)
    {
        Title = title;
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Res("WindowBgBrush");
        Foreground = Res("TextPrimaryBrush");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        IsLocalFile = initialLocal;

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(new TextBlock
        {
            Text = "支持：机场后台的 Clash / Mihomo 订阅链接（http/https 或 clash://install-config?url=...），或本地 Clash YAML 配置文件。不支持 v2ray/ss 通用订阅或单条节点链接。",
            FontSize = 11.5, Foreground = Res("TextMutedBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 0, 0, 12)
        });

        root.Children.Add(new TextBlock { Text = "订阅名称（显示在节点前缀与权重里）", FontSize = 12, Foreground = Res("TextSecondaryBrush"), Margin = new Thickness(0, 0, 0, 4) });
        _name = new TextBox { Style = St("AppTextBox"), Height = 32, Text = initialName ?? "", IsReadOnly = isEdit, ToolTip = "中文、字母、数字、空格、点、横线、下划线，1–24 个字符" };
        root.Children.Add(_name);
        if (string.IsNullOrEmpty(initialName))
            root.Children.Add(new TextBlock { Text = "例如：一元、朋友机场、备用订阅；不能用冒号/引号/括号", FontSize = 11, Foreground = Res("TextMutedBrush"), Margin = new Thickness(0, 4, 0, 0) });

        root.Children.Add(new TextBlock { Text = "订阅链接 或 本地 Clash 配置文件路径", FontSize = 12, Foreground = Res("TextSecondaryBrush"), Margin = new Thickness(0, 12, 0, 4) });
        _source = new TextBox { Style = St("AppTextBox"), Height = 32, Text = initialSource ?? "", TextWrapping = TextWrapping.NoWrap };
        root.Children.Add(_source);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var paste = new Button { Content = "从剪贴板粘贴链接", Style = St("GhostButton"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5 };
        paste.Click += (_, _) =>
        {
            try
            {
                string t = Clipboard.GetText() ?? "";
                if (!string.IsNullOrWhiteSpace(t)) { _source.Text = t.Trim(); IsLocalFile = false; }
            }
            catch { }
        };
        btnRow.Children.Add(paste);
        var pick = new Button { Content = "选择本地 Clash 配置…", Style = St("GhostButton"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Margin = new Thickness(8, 0, 0, 0) };
        pick.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = "选择 Clash / Mihomo 配置文件", Filter = "Clash/Mihomo 配置 (*.yaml;*.yml;*.txt)|*.yaml;*.yml;*.txt|所有文件 (*.*)|*.*", CheckFileExists = true };
            if (dlg.ShowDialog() == true)
            {
                _source.Text = dlg.FileName;
                IsLocalFile = true;
                if (string.IsNullOrWhiteSpace(_name.Text))
                {
                    string n = Path.GetFileNameWithoutExtension(dlg.FileName);
                    foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '-');
                    _name.Text = n.Length > 24 ? n.Substring(0, 24) : n;
                }
            }
        };
        btnRow.Children.Add(pick);
        root.Children.Add(btnRow);

        _typeHint = new TextBlock { FontSize = 11.5, Foreground = Res("AccentTextBrush"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        root.Children.Add(_typeHint);
        _source.TextChanged += (_, _) => UpdateTypeHint();
        UpdateTypeHint();

        root.Children.Add(new Border
        {
            Background = Res("AccentSoftBrush"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 10, 0, 0),
            Child = new TextBlock
            {
                Text = "· 链接订阅：先预检链接返回的是 Clash/Mihomo 格式，再写入 proxy-providers 并重启内核校验。\n· 本地配置：文件会复制到 core\\proxy_provider\\<名称>.yaml，原文件后续可删除。\n· 添加后：节点以 [名称] 为前缀，默认权重 1.00×；可在「智能选择」页调整权重，在「订阅」页展开查看节点与测速。\n· 操作失败会自动回滚配置并重启内核，不会把正在使用的配置弄坏。",
                FontSize = 11, Foreground = Res("TextSecondaryBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 18
            }
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "取消", Style = St("GhostButton"), MinWidth = 84 };
        cancel.IsCancel = true;
        cancel.Click += (_, _) => { DialogResult = false; };
        var ok = new Button { Content = isEdit ? "保存修改" : "添加并加载", Style = St("PrimaryButton"), MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) };
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_name.Text)) { MessageBox.Show(this, "请填写订阅名称。", title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            if (string.IsNullOrWhiteSpace(_source.Text)) { MessageBox.Show(this, "请填写订阅链接，或选择本地 Clash 配置文件。", title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            DialogResult = true;
        };
        actions.Children.Add(cancel);
        actions.Children.Add(ok);
        root.Children.Add(actions);

        Content = root;
    }

    private void UpdateTypeHint()
    {
        string s = (_source.Text ?? "").Trim();
        if (s.Length == 0) { _typeHint.Text = "尚未填写来源"; return; }
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("clash://", StringComparison.OrdinalIgnoreCase))
        {
            IsLocalFile = false;
            _typeHint.Text = "识别为：网络订阅链接（Clash/Mihomo YAML）";
        }
        else if (File.Exists(s))
        {
            IsLocalFile = true;
            _typeHint.Text = "识别为：本地 Clash 配置文件";
        }
        else
        {
            IsLocalFile = false;
            _typeHint.Text = "既不是 http(s)/clash:// 链接，也不是存在的本地文件";
        }
    }
}
