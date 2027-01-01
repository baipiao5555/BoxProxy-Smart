using System.Runtime.InteropServices;

namespace BoxProxyPC.Services;

/// <summary>Windows 系统代理（当前用户 Internet Settings），带原设置保存与还原。注册表读写走 advapi32 原生 API。</summary>
public class SystemProxyManager
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    public const string OurServer = "127.0.0.1:7890";
    private const string DefaultOverride = "localhost;127.*;10.*;172.16.*;172.17.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";

    private readonly SettingsService _settings;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
    private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
    private const int INTERNET_OPTION_REFRESH = 37;

    public SystemProxyManager(SettingsService settings) { _settings = settings; }

    public bool IsEnabledByUs()
    {
        try
        {
            uint? en = NativeRegistry.GetDword(KeyPath, "ProxyEnable");
            string server = NativeRegistry.GetString(KeyPath, "ProxyServer") ?? "";
            return en == 1 && server.Trim().Equals(OurServer, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void Notify()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
        }
        catch (Exception ex) { AppLog.Write("刷新系统代理通知失败: " + ex.Message); }
    }

    /// <summary>开启系统代理；首次开启前保存原有设置，关闭时还原。</summary>
    public void Enable()
    {
        try
        {
            uint curEn = NativeRegistry.GetDword(KeyPath, "ProxyEnable") ?? 0;
            string curServer = NativeRegistry.GetString(KeyPath, "ProxyServer") ?? "";
            string curOverride = NativeRegistry.GetString(KeyPath, "ProxyOverride") ?? "";

            if (!_settings.Current.HasSavedProxy && !(curEn == 1 && curServer.Trim().Equals(OurServer, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.Current.HasSavedProxy = true;
                _settings.Current.SavedProxyEnable = curEn == 1;
                _settings.Current.SavedProxyServer = curServer;
                _settings.Current.SavedProxyOverride = curOverride;
                _settings.Save();
            }

            NativeRegistry.SetDword(KeyPath, "ProxyEnable", 1);
            NativeRegistry.SetString(KeyPath, "ProxyServer", OurServer);
            string over = string.IsNullOrWhiteSpace(curOverride) || curOverride.Contains("127.*") ? curOverride : curOverride.TrimEnd(';') + ";" + DefaultOverride;
            if (string.IsNullOrWhiteSpace(over)) over = DefaultOverride;
            NativeRegistry.SetString(KeyPath, "ProxyOverride", over);
            Notify();
            AppLog.Write("系统代理已开启: " + OurServer + "（原设置：" + (curEn == 1 ? curServer : "未启用") + "）");
        }
        catch (Exception ex) { AppLog.Write("开启系统代理失败: " + ex); throw; }
    }

    /// <summary>关闭系统代理并还原进入前的设置。</summary>
    public void Disable(bool restore = true)
    {
        try
        {
            if (restore && _settings.Current.HasSavedProxy)
            {
                NativeRegistry.SetDword(KeyPath, "ProxyEnable", _settings.Current.SavedProxyEnable ? 1u : 0u);
                if (!string.IsNullOrEmpty(_settings.Current.SavedProxyServer)) NativeRegistry.SetString(KeyPath, "ProxyServer", _settings.Current.SavedProxyServer);
                if (!string.IsNullOrEmpty(_settings.Current.SavedProxyOverride)) NativeRegistry.SetString(KeyPath, "ProxyOverride", _settings.Current.SavedProxyOverride);
                _settings.Current.HasSavedProxy = false;
                _settings.Save();
                AppLog.Write("系统代理已关闭，已还原原设置: " + (_settings.Current.SavedProxyEnable ? _settings.Current.SavedProxyServer : "未启用"));
            }
            else
            {
                NativeRegistry.SetDword(KeyPath, "ProxyEnable", 0);
                AppLog.Write("系统代理已关闭");
            }
            Notify();
        }
        catch (Exception ex) { AppLog.Write("关闭系统代理失败: " + ex); }
    }
}
