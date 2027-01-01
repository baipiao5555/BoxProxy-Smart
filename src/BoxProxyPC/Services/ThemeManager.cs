using System.Windows;
using Microsoft.Win32;

namespace BoxProxyPC.Services;

/// <summary>浅色 / 深色 / 跟随系统：同一套布局，仅替换主题资源字典（Dark.xaml 即方案 A 的深色版）。</summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }
    private static bool _firstApply = true;
    public static event Action ThemeChanged;

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0;
        }
        catch { }
        return false;
    }

    public static void Apply(string theme)
    {
        bool dark = theme == "dark" || (theme == "system" && IsSystemDark());
        IsDark = dark;
        var app = Application.Current;
        if (app == null) return;
        var dict = new ResourceDictionary { Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) };
        var merged = app.Resources.MergedDictionaries;
        int idx = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            string src = merged[i].Source?.OriginalString ?? "";
            if (src == "Themes/Light.xaml" || src == "Themes/Dark.xaml") { idx = i; break; }
        }
        if (idx >= 0) merged[idx] = dict; else merged.Add(dict);
        // 同步 WPF-UI 的 Fluent 主题（滚动条、工具提示、对话框等控件随之切换浅/深色）
        // 首次启动且为默认浅色时 App.xaml 已合并 ui:ThemesDictionary Theme="Light"，跳过重复加载 WPF-UI 主题字典，节省启动时间
        if (!_firstApply || dark)
        {
            try
            {
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(dark ? Wpf.Ui.Appearance.ApplicationTheme.Dark : Wpf.Ui.Appearance.ApplicationTheme.Light, Wpf.Ui.Controls.WindowBackdropType.None, false);
            }
            catch { }
        }
        _firstApply = false;
        ThemeChanged?.Invoke();
    }
}
