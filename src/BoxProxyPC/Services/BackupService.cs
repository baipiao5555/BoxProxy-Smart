using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BoxProxyPC.Services;

/// <summary>备份/恢复：配置、缓存选路、订阅缓存、自定义规则、应用设置；恢复前自动安全备份，启动失败自动回滚。</summary>
public class BackupService
{
    private readonly SettingsService _settings;
    private readonly KernelManager _kernel;
    private readonly MihomoApi _api;
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public const string AppTag = "BoxProxyPC";
    public const int FormatVersion = 1;

    public BackupService(SettingsService settings, KernelManager kernel, MihomoApi api)
    {
        _settings = settings; _kernel = kernel; _api = api;
    }

    public string DefaultBackupPath() => Path.Combine(AppPaths.BackupsDir, $"BoxProxy-Backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip");

    public static string? ReadManifest(string zipPath)
    {
        try
        {
            using var za = ZipFile.OpenRead(zipPath);
            var e = za.GetEntry("manifest.json");
            if (e == null) return null;
            using var sr = new StreamReader(e.Open(), Utf8);
            string json = sr.ReadToEnd();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("app", out var app) || app.GetString() != AppTag) return null;
            if (!doc.RootElement.TryGetProperty("format", out var fmt) || fmt.GetInt32() != FormatVersion) return null;
            return json;
        }
        catch { return null; }
    }

    public static List<string> ListBackupEntries(string zipPath)
    {
        var list = new List<string>();
        try { using var za = ZipFile.OpenRead(zipPath); foreach (var e in za.Entries) if (!string.IsNullOrEmpty(e.Name)) list.Add(e.FullName); } catch { }
        return list;
    }

    /// <summary>创建备份（会短暂停止内核以保证缓存一致性，随后自动恢复运行）。</summary>
    public async Task<string> CreateBackupAsync(string? destination = null, bool manageKernel = true)
    {
        string dest = destination ?? DefaultBackupPath();
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        bool wasRunning = _kernel.IsRunning;
        if (manageKernel && wasRunning) await _kernel.StopAsync();
        try
        {
            BuildZip(dest);
        }
        finally
        {
            if (manageKernel && wasRunning)
            {
                try { await _kernel.StartAsync(); } catch (Exception ex) { AppLog.Write("备份后重启内核失败: " + ex.Message); }
            }
        }
        _settings.Current.LastBackupPath = dest;
        _settings.Save();
        AppLog.Write("已创建备份: " + dest);
        return dest;
    }

    private static void AddText(ZipArchive za, string name, string text)
    {
        var e = za.CreateEntry(name, CompressionLevel.Optimal);
        using var s = e.Open();
        using var sw = new StreamWriter(s, Utf8);
        sw.Write(text);
    }

    private void BuildZip(string dest)
    {
        string tmpZip = dest + ".tmp";
        if (File.Exists(tmpZip)) File.Delete(tmpZip);
        using (var za = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
        {
            var manifest = new
            {
                app = AppTag, format = FormatVersion, version = AppMeta.Version,
                createdAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                note = "BoxProxy Smart 备份：core/config.yaml、cache.db、proxy_provider/*、自定义规则、data/settings.json",
                files = new[] { "core/config.yaml", "core/cache.db", "core/proxy_provider/*", "core/rules/自定义规则.list", "core/rules/WebRTC.list", "data/settings.json" }
            };
            AddText(za, "manifest.json", JsonSerializer.Serialize(manifest, JsonOpts));

            void AddFile(string disk, string entry)
            {
                if (File.Exists(disk)) za.CreateEntryFromFile(disk, entry, CompressionLevel.Optimal);
            }
            AddFile(AppPaths.ConfigPath, "core/config.yaml");
            AddFile(AppPaths.CacheDb, "core/cache.db");
            foreach (var extra in new[] { "自定义规则.list", "WebRTC.list" })
                AddFile(Path.Combine(AppPaths.RulesDir, extra), "core/rules/" + extra);
            if (Directory.Exists(AppPaths.ProviderDir))
                foreach (var f in Directory.GetFiles(AppPaths.ProviderDir))
                    za.CreateEntryFromFile(f, "core/proxy_provider/" + Path.GetFileName(f), CompressionLevel.Optimal);
            AddFile(AppPaths.SettingsPath, "data/settings.json");
        }
        File.Move(tmpZip, dest, true);
    }

    private static void ExtractTo(string zipPath, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        string fullTarget = Path.GetFullPath(targetDir);
        using var za = ZipFile.OpenRead(zipPath);
        foreach (var e in za.Entries)
        {
            if (string.IsNullOrEmpty(e.Name)) continue;
            string rel = e.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string dest = Path.GetFullPath(Path.Combine(fullTarget, rel));
            if (!dest.StartsWith(fullTarget + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("备份包包含非法路径: " + e.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
        }
    }

    private void ApplyFromExtracted(string dir)
    {
        string cfg = Path.Combine(dir, "core", "config.yaml");
        if (!File.Exists(cfg)) throw new InvalidOperationException("备份中缺少 core/config.yaml");
        string cfgText = File.ReadAllText(cfg, Utf8);
        if (!cfgText.Contains("- name: 智能选择") || !cfgText.Contains("proxies:"))
            throw new InvalidOperationException("备份里的 config.yaml 不是有效的 BoxProxy Smart 配置");

        File.Copy(cfg, AppPaths.ConfigPath, true);
        string cache = Path.Combine(dir, "core", "cache.db");
        if (File.Exists(cache)) File.Copy(cache, AppPaths.CacheDb, true);

        string provSrc = Path.Combine(dir, "core", "proxy_provider");
        if (Directory.Exists(provSrc))
        {
            Directory.CreateDirectory(AppPaths.ProviderDir);
            foreach (var old in Directory.GetFiles(AppPaths.ProviderDir)) File.Delete(old);
            foreach (var f in Directory.GetFiles(provSrc)) File.Copy(f, Path.Combine(AppPaths.ProviderDir, Path.GetFileName(f)), true);
        }
        foreach (var extra in new[] { "自定义规则.list", "WebRTC.list" })
        {
            string src = Path.Combine(dir, "core", "rules", extra);
            if (File.Exists(src))
            {
                Directory.CreateDirectory(AppPaths.RulesDir);
                File.Copy(src, Path.Combine(AppPaths.RulesDir, extra), true);
            }
        }
        string setSrc = Path.Combine(dir, "data", "settings.json");
        if (File.Exists(setSrc))
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.Copy(setSrc, AppPaths.SettingsPath, true);
            _settings.ReloadFromDisk();
        }
        AutoStartManager.SetEnabled(_settings.Current.AutoStart);
    }

    /// <summary>从备份恢复。恢复后启动内核并校验「智能选择」存在；任一步失败自动回滚到恢复前状态。</summary>
    public async Task<string> RestoreBackupAsync(string zipPath)
    {
        string? manifest = ReadManifest(zipPath);
        if (manifest == null) throw new InvalidOperationException("这不是有效的 BoxProxy Smart 备份包（manifest 校验失败）");
        if (ListBackupEntries(zipPath).All(n => n != "core/config.yaml")) throw new InvalidOperationException("备份包中缺少 core/config.yaml");

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string safetyZip = Path.Combine(AppPaths.BackupsDir, $"pre-restore-{stamp}.zip");
        string tmpNew = Path.Combine(AppPaths.TmpDir, "restore-new-" + Guid.NewGuid().ToString("N"));
        string tmpRollback = Path.Combine(AppPaths.TmpDir, "restore-rollback-" + Guid.NewGuid().ToString("N"));
        bool wasRunning = _kernel.IsRunning;
        if (wasRunning) await _kernel.StopAsync();
        Directory.CreateDirectory(AppPaths.BackupsDir);
        Directory.CreateDirectory(AppPaths.TmpDir);

        // 恢复前先给当前状态拍一份安全快照
        BuildZip(safetyZip);
        try
        {
            ExtractTo(zipPath, tmpNew);
            ApplyFromExtracted(tmpNew);
            await _kernel.StartAsync();
            var proxies = await _api.GetProxiesAsync();
            if (!proxies.ContainsKey("智能选择")) throw new InvalidOperationException("恢复后内核未加载到「智能选择」策略组");
            _settings.Current.LastRestorePath = zipPath;
            _settings.Current.LastBackupPath = safetyZip;
            _settings.Save();
            AppLog.Write($"恢复成功: {zipPath}; 恢复前快照: {safetyZip}");
            return $"恢复成功。\n恢复来源：{zipPath}\n恢复前的安全快照：{safetyZip}";
        }
        catch (Exception ex)
        {
            AppLog.Write("恢复失败，开始自动回滚: " + ex);
            try
            {
                try { await _kernel.StopAsync(); } catch { }
                if (!File.Exists(safetyZip)) throw new InvalidOperationException("找不到恢复前快照，无法回滚");
                if (Directory.Exists(tmpRollback)) Directory.Delete(tmpRollback, true);
                ExtractTo(safetyZip, tmpRollback);
                ApplyFromExtracted(tmpRollback);
                await _kernel.StartAsync();
                AppLog.Write("已回滚到恢复前状态并重启内核");
            }
            catch (Exception rex)
            {
                AppLog.Write("回滚失败: " + rex);
                throw new InvalidOperationException("恢复失败，且自动回滚也失败，请手动检查。\n恢复错误：" + ex.Message + "\n回滚错误：" + rex.Message, ex);
            }
            throw new InvalidOperationException("恢复失败，已自动回滚到恢复前状态并重启内核。\n原因：" + ex.Message, ex);
        }
        finally
        {
            try { if (Directory.Exists(tmpNew)) Directory.Delete(tmpNew, true); } catch { }
            try { if (Directory.Exists(tmpRollback)) Directory.Delete(tmpRollback, true); } catch { }
        }
    }
}
