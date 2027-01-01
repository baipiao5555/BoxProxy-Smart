using System.Diagnostics;
using System.IO;

namespace BoxProxyPC.Services;

/// <summary>开机自启动：写入当前用户 Run 键，带 --autostart 参数，登录后由 App 静默进托盘。使用 advapi32 原生 API，避免 .NET 10 RegistryKey 写权限限制。</summary>
public static class AutoStartManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BoxProxyPC";

    private static string Command => $"\"{Path.Combine(AppPaths.BaseDir, "BoxProxyPC.exe")}\" --autostart";

    public static bool IsEnabled()
    {
        try
        {
            string val = NativeRegistry.GetString(RunKey, ValueName);
            return !string.IsNullOrEmpty(val) && val.Contains("BoxProxyPC", StringComparison.OrdinalIgnoreCase) && val.Contains("--autostart", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) { AppLog.Write("读取开机自启动失败: " + ex.Message); return false; }
    }

    public static string CurrentValue()
    {
        try { return NativeRegistry.GetString(RunKey, ValueName) ?? ""; }
        catch { return ""; }
    }

    public const string TaskName = "BoxProxyPC-AutoStart";
    private static string ExePath => Path.Combine(AppPaths.BaseDir, "BoxProxyPC.exe");

    private static (int Code, string Output) RunSchtasks(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi);
            string o1 = p.StandardOutput.ReadToEnd(), o2 = p.StandardError.ReadToEnd();
            p.WaitForExit(8000);
            return (p.HasExited ? p.ExitCode : -1, (o1 + " " + o2).Trim());
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    public static bool IsTaskInstalled() => RunSchtasks($"/Query /TN \"{TaskName}\"").Code == 0;

    /// <summary>创建登录时以最高权限运行的计划任务：BoxProxyPC.exe --autostart --tun-on（无需 UAC 即实现开机无感 TUN）。需管理员权限。</summary>
    public static void InstallTask()
    {
        string tr = $"\\\"{ExePath}\\\" --autostart --tun-on";
        var r = RunSchtasks($"/Create /TN \"{TaskName}\" /TR \"{tr}\" /SC ONLOGON /RL HIGHEST /F");
        if (r.Code != 0) throw new InvalidOperationException("创建高权限计划任务失败（需要管理员权限）: " + r.Output);
        AppLog.Write("已创建开机无感 TUN 计划任务: " + TaskName + " -> " + tr);
    }

    public static void RemoveTask()
    {
        var r = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
        AppLog.Write("删除开机无感 TUN 计划任务: " + TaskName + " code=" + r.Code);
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled) NativeRegistry.SetString(RunKey, ValueName, Command);
        else NativeRegistry.DeleteValue(RunKey, ValueName);
        AppLog.Write($"开机自启动 -> {enabled} ({Command})");
    }
}
