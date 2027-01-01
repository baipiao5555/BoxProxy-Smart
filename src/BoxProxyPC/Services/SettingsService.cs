using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BoxProxyPC.Services;

public class AppSettings
{
    public string Theme { get; set; } = "light";                 // light / dark / system
    public bool AutoStart { get; set; } = true;                  // 开机自启动（--autostart 静默进托盘），首次运行自动写入当前路径
    public bool AutoEnableSystemProxy { get; set; } = true;      // 启动内核后自动设置系统代理
    public bool ProxyGuard { get; set; } = true;                 // 系统代理守护：被其他软件改掉时自动恢复为 127.0.0.1:7890
    public bool AskOnClose { get; set; } = true;                 // 点击 × 时弹出选择框（最小化到托盘 / 退出程序）
    public bool CloseToTray { get; set; } = true;                // 不询问时（或记住选择后）直接最小化到托盘
    public bool AllowLan { get; set; } = false;                  // 允许局域网共享（修改 config.yaml 后重启内核）
    public bool TunEnabled { get; set; } = false;                // 用户期望的 TUN 状态（仅管理员会话可生效）
    public bool RunAsServiceTask { get; set; } = false;          // 开机无感 TUN：登录时以最高权限计划任务运行 --autostart --tun-on
    public string TestUrl { get; set; } = "https://www.gstatic.com/generate_204";
    public bool HasSavedProxy { get; set; } = false;             // 是否保存过系统原有代理设置
    public bool SavedProxyEnable { get; set; } = false;
    public string SavedProxyServer { get; set; } = "";
    public string SavedProxyOverride { get; set; } = "";
    public string LastBackupPath { get; set; } = "";
    public string LastRestorePath { get; set; } = "";
    // ---- 更新与订阅相关设置 ----
    public bool AutoCheckKernelUpdate { get; set; } = true;      // 启动/定时自动检查 Smart 内核更新
    public bool AutoDownloadKernelUpdate { get; set; } = false;  // 发现内核更新后自动下载并替换（会校验 SHA-256）
    public bool AutoCheckAppUpdate { get; set; } = true;         // 自动检查本软件更新（需配置 GitHub 仓库）
    public bool UpdateSubsOnStart { get; set; } = false;         // 启动后自动刷新全部订阅
    public string SoftwareRepo { get; set; } = "";               // 软件 GitHub 仓库 owner/repo（发布后填写）
    public string LastKernelCheck { get; set; } = "";
    public string LastAppCheck { get; set; } = "";
    public HashSet<string> FavoriteNodes { get; set; } = new(); // 节点收藏（完整节点名）
}

public class SettingsService
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsPath, Utf8), JsonOpts);
                if (s != null) { Current = s; Normalize(); return; }
            }
        }
        catch (Exception ex) { AppLog.Write("读取设置失败，使用默认值: " + ex.Message); }
        Current = new AppSettings();
        Save();
    }

    private void Normalize()
    {
        if (Current.Theme != "light" && Current.Theme != "dark" && Current.Theme != "system") Current.Theme = "light";
        if (string.IsNullOrWhiteSpace(Current.TestUrl)) Current.TestUrl = "https://www.gstatic.com/generate_204";
        Current.SavedProxyServer ??= "";
        Current.SavedProxyOverride ??= "";
        Current.LastBackupPath ??= "";
        Current.LastRestorePath ??= "";
        Current.SoftwareRepo = (Current.SoftwareRepo ?? "").Trim();
        Current.LastKernelCheck ??= "";
        Current.LastAppCheck ??= "";
        Current.FavoriteNodes ??= new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            string tmp = AppPaths.SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts), Utf8);
            File.Move(tmp, AppPaths.SettingsPath, true);
        }
        catch (Exception ex) { AppLog.Write("保存设置失败: " + ex.Message); }
    }

    public void ReloadFromDisk()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsPath)) return;
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsPath, Utf8), JsonOpts);
            if (s != null) { Current = s; Normalize(); }
        }
        catch (Exception ex) { AppLog.Write("重新加载设置失败: " + ex.Message); }
    }
}
