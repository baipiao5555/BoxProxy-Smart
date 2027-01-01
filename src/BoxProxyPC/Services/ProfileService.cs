using System.IO;
using System.Text.RegularExpressions;

namespace BoxProxyPC.Services;

public class ProfileInfo
{
    public string Name { get; set; } = "";
    public DateTime SavedAt { get; set; }
    public long Size { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>配置档（Profile）：把当前 config.yaml + 订阅缓存 + 自定义规则 + 设置保存为命名快照，可一键切换；底层复用备份/恢复（含恢复前安全快照与失败回滚）。</summary>
public class ProfileService
{
    private readonly BackupService _backup;
    public static readonly string Dir = Path.Combine(AppPaths.DataDir, "profiles");
    private static string ActiveFile => Path.Combine(Dir, "active.txt");

    public ProfileService(BackupService backup) { _backup = backup; Directory.CreateDirectory(Dir); }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 30 || !Regex.IsMatch(name.Trim(), @"^[\w\u4e00-\u9fff][\w\u4e00-\u9fff .\-]{0,29}$"))
            throw new InvalidOperationException("配置档名称只能包含中文、字母、数字、空格、点、横线、下划线，长度 1–30");
    }

    public string ActiveName
    {
        get { try { return File.Exists(ActiveFile) ? File.ReadAllText(ActiveFile).Trim() : ""; } catch { return ""; } }
        private set { try { Directory.CreateDirectory(Dir); File.WriteAllText(ActiveFile, value ?? ""); } catch { } }
    }

    public string PathOf(string name) => Path.Combine(Dir, name + ".zip");

    public List<ProfileInfo> List()
    {
        Directory.CreateDirectory(Dir);
        string active = ActiveName;
        var list = new List<ProfileInfo>();
        foreach (var f in Directory.GetFiles(Dir, "*.zip"))
        {
            var fi = new FileInfo(f);
            string name = Path.GetFileNameWithoutExtension(f);
            list.Add(new ProfileInfo { Name = name, SavedAt = fi.LastWriteTime, Size = fi.Length, IsActive = name == active });
        }
        return list.OrderByDescending(p => p.IsActive).ThenByDescending(p => p.SavedAt).ToList();
    }

    public async Task<string> SaveCurrentAsync(string rawName)
    {
        string name = (rawName ?? "").Trim();
        ValidateName(name);
        Directory.CreateDirectory(Dir);
        string path = PathOf(name);
        await _backup.CreateBackupAsync(path, manageKernel: true);
        ActiveName = name;
        AppLog.Write($"配置档已保存: {name} -> {path}");
        return path;
    }

    public async Task<string> ApplyAsync(string rawName)
    {
        string name = (rawName ?? "").Trim();
        ValidateName(name);
        string path = PathOf(name);
        if (!File.Exists(path)) throw new InvalidOperationException("配置档不存在: " + name);
        string msg = await _backup.RestoreBackupAsync(path);
        ActiveName = name;
        AppLog.Write($"已切换到配置档: {name}");
        return msg;
    }

    public void Delete(string rawName)
    {
        string name = (rawName ?? "").Trim();
        ValidateName(name);
        string path = PathOf(name);
        if (File.Exists(path)) File.Delete(path);
        if (ActiveName == name) ActiveName = "";
        AppLog.Write($"已删除配置档: {name}");
    }
}
