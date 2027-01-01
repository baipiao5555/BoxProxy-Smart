using System.IO;
using System.Text;

namespace BoxProxyPC.Services;

public static class AppPaths
{
    public static string BaseDir => AppContext.BaseDirectory;
    public static string CoreDir => Path.Combine(BaseDir, "core");
    public static string CoreExe => Path.Combine(CoreDir, "mihomo-smart.exe");
    public static string ConfigPath => Path.Combine(CoreDir, "config.yaml");
    public static string CacheDb => Path.Combine(CoreDir, "cache.db");
    public static string ProviderDir => Path.Combine(CoreDir, "proxy_provider");
    public static string RulesDir => Path.Combine(CoreDir, "rules");
    public static string DataDir => Path.Combine(BaseDir, "data");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string BackupsDir => Path.Combine(DataDir, "backups");
    public static string AppIcon => Path.Combine(BaseDir, "assets", "app.ico");
    public static string TmpDir => Path.Combine(DataDir, "tmp");

    public static void EnsureData()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(TmpDir);
    }

    public static string FormatGb(long bytes) => (bytes / 1073741824.0).ToString("0.00") + " GB";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        double v = bytes;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? bytes + " B" : v.ToString(i == 1 ? "0" : "0.0") + " " + units[i];
    }

    public static string FormatSpeed(long bytesPerSec)
    {
        if (bytesPerSec < 1024) return bytesPerSec + " B/s";
        double v = bytesPerSec;
        string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return v.ToString(v >= 100 ? "0" : "0.0") + " " + units[i];
    }
}

public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false);

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDir);
            string path = Path.Combine(AppPaths.LogsDir, "app.log");
            lock (Gate)
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                {
                    string old = path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n", Utf8);
            }
        }
        catch { /* 日志失败不影响主流程 */ }
    }
}

public static class AppMeta
{
    public const string Version = "1.4.4";
    public const string Name = "BoxProxy Smart";
}
