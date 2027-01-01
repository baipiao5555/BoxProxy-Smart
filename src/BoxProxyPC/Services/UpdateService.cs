using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BoxProxyPC.Services;

public class KernelUpdateInfo
{
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public string CurrentVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool HasUpdate { get; set; }
    public string CheckedAt { get; set; } = "";
}

public class AppUpdateInfo
{
    public bool Ok { get; set; }
    public bool Configured { get; set; }
    public string Error { get; set; } = "";
    public string CurrentVersion { get; set; } = AppMeta.Version;
    public string LatestTag { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public bool HasUpdate { get; set; }
    public string CheckedAt { get; set; } = "";
}

/// <summary>更新中心：Smart 内核（vernesong/mihomo 官方发布，SHA-256 校验、失败回退）与软件自身（GitHub Releases，只检查不自动上传/安装）。</summary>
public class UpdateService
{
    private const string KernelRepo = "vernesong/mihomo";
    private const string KernelAssetPrefix = "mihomo-windows-amd64-compatible-";
    private readonly SettingsService _settings;
    private readonly KernelManager _kernel;
    private readonly MihomoApi _api;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private System.Threading.Timer _periodic;
    private int _startupRunning;

    public KernelUpdateInfo LastKernel { get; private set; } = new();
    public AppUpdateInfo LastApp { get; set; } = new();
    public event Action<string> Notify;
    public event Action Changed;
    public event Action KernelInstalled;

    public UpdateService(SettingsService settings, KernelManager kernel, MihomoApi api)
    {
        _settings = settings; _kernel = kernel; _api = api;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BoxProxyPC/" + AppMeta.Version);
    }

    public string CurrentKernelVersion()
    {
        string v = _kernel.KernelVersion;
        if (string.IsNullOrEmpty(v))
        {
            // 内核未运行时从 exe 版本推断不了 release tag，回退到随包校验过的版本
            v = "alpha-smart-ff00ee3";
        }
        return v;
    }

    private static string Hex(byte[] data) => Convert.ToHexString(data).ToLowerInvariant();

    private async Task<string> GetStringAsync(string url)
    {
        try
        {
            using var resp = await _http.GetAsync(url);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync();
        }
        catch (Exception) when (!url.StartsWith("https://v4.gh-proxy.org/", StringComparison.OrdinalIgnoreCase))
        {
            // 直连失败时用 gh-proxy 镜像重试一次
            using var resp = await _http.GetAsync("https://v4.gh-proxy.org/" + url);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync();
        }
    }

    /// <summary>检查 Smart 内核最新版本：解析 GitHub 发布资源列表 + checksums.txt，不调用有匿名限流的 API。</summary>
    public async Task<KernelUpdateInfo> CheckKernelAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var info = new KernelUpdateInfo { CurrentVersion = CurrentKernelVersion(), CheckedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
            try
            {
                string html = await GetStringAsync($"https://github.com/{KernelRepo}/releases/expanded_assets/Prerelease-Alpha");
                var m = Regex.Match(html, "(mihomo-windows-amd64-compatible-(alpha-smart-[0-9a-fA-F]+)\\.zip)");
                if (!m.Success) throw new InvalidOperationException("未在发布页找到 Windows Smart 内核资源");
                string asset = m.Groups[1].Value;
                string latest = m.Groups[2].Value.ToLowerInvariant();
                string checks = await GetStringAsync($"https://github.com/{KernelRepo}/releases/download/Prerelease-Alpha/checksums.txt");
                var cm = Regex.Match(checks, @"(?im)^\s*([0-9a-f]{64})\s+\*?\.?/?mihomo-windows-amd64-compatible-" + Regex.Escape(latest) + @"\.zip\s*$");
                string sha = cm.Success ? cm.Groups[1].Value.ToLowerInvariant() : "";
                info.LatestVersion = latest;
                info.AssetName = asset;
                info.AssetUrl = $"https://github.com/{KernelRepo}/releases/download/Prerelease-Alpha/{asset}";
                info.Sha256 = sha;
                info.HasUpdate = !string.Equals(info.CurrentVersion, latest, StringComparison.OrdinalIgnoreCase);
                info.Ok = true;
                _settings.Current.LastKernelCheck = info.CheckedAt;
                _settings.Save();
            }
            catch (Exception ex)
            {
                info.Ok = false; info.Error = ex.Message;
                AppLog.Write("检查内核更新失败: " + ex.Message);
            }
            LastKernel = info;
            Changed?.Invoke();
            return info;
        }
        finally { _gate.Release(); }
    }

    /// <summary>下载并安装新版 Smart 内核：SHA-256 校验 → 备份旧内核 → 替换 → 启动校验版本，失败自动回退。</summary>
    public async Task<bool> InstallKernelAsync(KernelUpdateInfo info, Action<string> progress = null)
    {
        if (info == null || !info.Ok || string.IsNullOrEmpty(info.AssetUrl) || info.Sha256.Length != 64)
            throw new InvalidOperationException("没有可用的内核更新信息，请先检查更新");
        if (!info.HasUpdate) { progress?.Invoke("当前已是最新内核"); return false; }

        await _gate.WaitAsync();
        string tmpDir = Path.Combine(AppPaths.TmpDir, "kernel-update-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        string backup = "";
        try
        {
            Directory.CreateDirectory(tmpDir);
            string zip = Path.Combine(tmpDir, "kernel.zip");
            progress?.Invoke("正在下载新内核…");
            using (var resp = await _http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(zip);
                await using var s = await resp.Content.ReadAsStreamAsync();
                await s.CopyToAsync(fs);
            }
            string sha = Hex(SHA256.HashData(await File.ReadAllBytesAsync(zip)));
            if (!sha.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SHA-256 校验失败，已放弃安装（文件可能下载损坏）");

            string newExe = Path.Combine(tmpDir, "mihomo-smart.exe");
            using (var za = ZipFile.OpenRead(zip))
            {
                var entry = za.Entries.FirstOrDefault(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                if (entry == null) throw new InvalidOperationException("内核压缩包里没有 exe 文件");
                entry.ExtractToFile(newExe, true);
            }
            var head = new byte[2];
            await using (var fs = File.OpenRead(newExe)) await fs.ReadAsync(head.AsMemory(0, 2));
            if (head[0] != (byte)'M' || head[1] != (byte)'Z') throw new InvalidOperationException("下载到的内核文件不是有效的 Windows 可执行文件");

            string oldVer = info.CurrentVersion;
            string backupDir = Path.Combine(AppPaths.DataDir, "kernel-backup");
            Directory.CreateDirectory(backupDir);
            backup = Path.Combine(backupDir, $"mihomo-smart-{oldVer}-{DateTime.Now:yyyyMMddHHmmss}.exe");

            progress?.Invoke("正在替换内核并重启…");
            if (_kernel.IsRunning) await _kernel.StopAsync();
            File.Copy(AppPaths.CoreExe, backup, true);
            File.Copy(newExe, AppPaths.CoreExe, true);
            try
            {
                await _kernel.StartAsync();
                string newVer = _kernel.KernelVersion;
                if (!string.Equals(newVer, info.LatestVersion, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"新内核版本校验不一致：期望 {info.LatestVersion}，实际 {newVer}");
            }
            catch
            {
                try { await _kernel.StopAsync(); } catch { }
                try { if (File.Exists(backup)) File.Copy(backup, AppPaths.CoreExe, true); } catch { }
                try { await _kernel.StartAsync(); } catch { }
                throw;
            }

            LastKernel = new KernelUpdateInfo
            {
                Ok = true, CurrentVersion = info.LatestVersion, LatestVersion = info.LatestVersion,
                AssetName = info.AssetName, AssetUrl = info.AssetUrl, Sha256 = info.Sha256, HasUpdate = false, CheckedAt = info.CheckedAt
            };
            AppLog.Write($"Smart 内核已更新: {oldVer} -> {info.LatestVersion}，旧版备份: {backup}");
            _settings.Save();
            Changed?.Invoke();
            KernelInstalled?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write("安装内核更新失败: " + ex.Message);
            throw new InvalidOperationException("内核更新失败，已回退旧版本：" + ex.Message, ex);
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            _gate.Release();
        }
    }

    /// <summary>检查软件自身更新：GitHub Releases 的 latest 重定向（无需 API token，不会触发上传）。</summary>
    public async Task<AppUpdateInfo> CheckAppAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var info = new AppUpdateInfo { CurrentVersion = AppMeta.Version, CheckedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
            string repo = (_settings.Current.SoftwareRepo ?? "").Trim();
            if (string.IsNullOrEmpty(repo) || !Regex.IsMatch(repo, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
            {
                info.Ok = false; info.Configured = false;
                info.Error = "尚未配置 GitHub 仓库（格式 owner/repo）；软件发布到 GitHub 后填写即可检查更新。";
                LastApp = info; Changed?.Invoke();
                return info;
            }
            try
            {
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var hc = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
                hc.DefaultRequestHeaders.UserAgent.ParseAdd("BoxProxyPC/" + AppMeta.Version);
                using var resp = await hc.GetAsync($"https://github.com/{repo}/releases/latest");
                string loc = resp.Headers.Location?.ToString() ?? "";
                var m = Regex.Match(loc, @"/releases/tag/([^/?#]+)");
                if (!m.Success) throw new InvalidOperationException($"仓库 {repo} 尚无公开的 Releases 发布版本（HTTP {(int)resp.StatusCode}）");
                string tag = Uri.UnescapeDataString(m.Groups[1].Value);
                string norm = tag.TrimStart('v', 'V');
                int cut = norm.IndexOf('-');
                if (cut > 0) norm = norm.Substring(0, cut);
                if (!Version.TryParse(norm, out var latest)) throw new InvalidOperationException("无法解析发布版本号: " + tag);
                var cur = Version.Parse(AppMeta.Version);
                info.LatestTag = tag;
                info.HtmlUrl = $"https://github.com/{repo}/releases/tag/{Uri.EscapeDataString(tag)}";
                info.HasUpdate = latest > cur;
                info.Ok = true; info.Configured = true;
                _settings.Current.LastAppCheck = info.CheckedAt;
                _settings.Save();
            }
            catch (Exception ex)
            {
                info.Ok = false; info.Configured = true; info.Error = ex.Message;
                AppLog.Write("检查软件更新失败: " + ex.Message);
            }
            LastApp = info;
            Changed?.Invoke();
            return info;
        }
        finally { _gate.Release(); }
    }

    /// <summary>启动后的后台自动检查（不阻塞 UI；自动更新内核只在用户开启开关时执行）。</summary>
    public async Task RunStartupChecksAsync(bool autostart)
    {
        if (Interlocked.Exchange(ref _startupRunning, 1) == 1) return;
        try
        {
            await Task.Delay(autostart ? 15000 : 3500);
            if (_settings.Current.AutoCheckKernelUpdate)
            {
                var info = await CheckKernelAsync();
                if (info.Ok && info.HasUpdate)
                {
                    if (_settings.Current.AutoDownloadKernelUpdate)
                    {
                        Notify?.Invoke($"发现新 Smart 内核 {info.LatestVersion}，正在自动更新…");
                        try
                        {
                            await InstallKernelAsync(info, m => Notify?.Invoke(m));
                            Notify?.Invoke($"Smart 内核已自动更新到 {info.LatestVersion}");
                        }
                        catch (Exception ex) { Notify?.Invoke("自动更新内核失败：" + ex.Message); }
                    }
                    else Notify?.Invoke($"发现新 Smart 内核 {info.LatestVersion}（当前 {info.CurrentVersion}），可在 设置 → 更新 中手动更新");
                }
            }
            if (_settings.Current.AutoCheckAppUpdate && !string.IsNullOrWhiteSpace(_settings.Current.SoftwareRepo))
            {
                var ai = await CheckAppAsync();
                if (ai.Ok && ai.HasUpdate) Notify?.Invoke($"发现软件新版本 {ai.LatestTag}（当前 v{AppMeta.Version}），可在 设置 → 更新 中打开发布页");
            }
            if (_settings.Current.UpdateSubsOnStart && _kernel.IsRunning)
            {
                try
                {
                    var provs = await _api.GetProxyProvidersAsync();
                    foreach (var p in provs.Where(x => x.VehicleType.Equals("HTTP", StringComparison.OrdinalIgnoreCase)))
                        await _api.UpdateProxyProviderAsync(p.Name);
                    AppLog.Write("启动时订阅刷新完成");
                    Notify?.Invoke("启动时订阅刷新完成");
                }
                catch (Exception ex) { AppLog.Write("启动时刷新订阅失败: " + ex.Message); }
            }
        }
        catch (Exception ex) { AppLog.Write("后台检查更新异常: " + ex.Message); }
        finally { Interlocked.Exchange(ref _startupRunning, 0); }
    }

    public void StartPeriodicChecks()
    {
        _periodic ??= new System.Threading.Timer(async _ =>
        {
            try
            {
                if (_settings.Current.AutoCheckKernelUpdate) await CheckKernelAsync();
                if (_settings.Current.AutoCheckAppUpdate && !string.IsNullOrWhiteSpace(_settings.Current.SoftwareRepo)) await CheckAppAsync();
            }
            catch (Exception ex) { AppLog.Write("定时检查更新异常: " + ex.Message); }
        }, null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
    }
}
