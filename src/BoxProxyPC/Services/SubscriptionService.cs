using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace BoxProxyPC.Services;

public class ProviderConfig
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>应用内订阅管理：添加/编辑/删除/导入本地 Clash 配置；写入 proxy-providers、总模式与智能选择分组、policy-priority，重启内核校验，失败回滚。</summary>
public class SubscriptionService
{
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly Regex NameRx = new(@"^[\w\u4e00-\u9fff][\w\u4e00-\u9fff .\-]{0,23}$");
    private readonly SettingsService _settings;
    private readonly KernelManager _kernel;
    private readonly MihomoApi _api;
    private readonly HttpClient _http;

    public SubscriptionService(SettingsService settings, KernelManager kernel, MihomoApi api)
    {
        _settings = settings; _kernel = kernel; _api = api;
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = true, UseProxy = false }; // 与内核直连下载保持一致，避免系统代理里的其他客户端干扰预检
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "clash-verge/v1.7.7");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
    }

    // ---------------- 配置解析 ----------------

    public List<ProviderConfig> GetConfigured(string text = null)
    {
        text ??= File.ReadAllText(AppPaths.ConfigPath, Utf8);
        var list = new List<ProviderConfig>();
        int secStart, secEnd;
        if (!TryProviderSection(text, out secStart, out secEnd)) return list;
        string section = text.Substring(secStart, secEnd - secStart);
        ProviderConfig cur = null;
        foreach (var raw in section.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith("  ") && !line.StartsWith("   ") && line.EndsWith(":"))
            {
                if (cur != null) list.Add(cur);
                cur = new ProviderConfig { Name = line.Trim().TrimEnd(':').Trim('\'', '"') };
            }
            else if (cur != null && line.StartsWith("    ") && !line.StartsWith("     "))
            {
                string t = line.Trim();
                if (t.StartsWith("type:")) cur.Type = t.Substring(5).Trim().Trim('\'', '"');
                else if (t.StartsWith("url:")) cur.Url = t.Substring(4).Trim().Trim('\'', '"');
                else if (t.StartsWith("path:")) cur.Path = t.Substring(5).Trim().Trim('\'', '"');
            }
        }
        if (cur != null) list.Add(cur);
        return list;
    }

    private static bool TryProviderSection(string text, out int start, out int end)
    {
        int header = text.IndexOf("\nproxy-providers:\n", StringComparison.Ordinal);
        if (header >= 0) start = header + 1;
        else if (text.StartsWith("proxy-providers:\n", StringComparison.Ordinal)) start = 0;
        else { start = end = -1; return false; }
        int content = text.IndexOf('\n', start) + 1;
        end = NextTopLevel(text, content);
        return true;
    }

    private static int NextTopLevel(string text, int from)
    {
        int pos = from;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0) return text.Length;
            string line = text.Substring(pos, nl - pos).TrimEnd('\r');
            if (line.Length > 0 && line[0] != ' ' && line[0] != '\t' && line[0] != '#') return pos;
            pos = nl + 1;
        }
        return text.Length;
    }

    private static bool FindProviderBlock(string text, string name, out int start, out int end)
    {
        start = end = -1;
        if (!TryProviderSection(text, out int secStart, out int secEnd)) return false;
        int content = text.IndexOf('\n', secStart) + 1;
        int pos = content;
        while (pos < secEnd)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0 || nl > secEnd) nl = secEnd;
            string line = text.Substring(pos, nl - pos).TrimEnd('\r');
            if (line.StartsWith("  ") && !line.StartsWith("   ") && line.EndsWith(":"))
            {
                string key = line.Trim().TrimEnd(':').Trim('\'', '"');
                if (key == name)
                {
                    start = pos;
                    int p = nl < secEnd ? nl + 1 : secEnd;
                    while (p < secEnd)
                    {
                        int n2 = text.IndexOf('\n', p);
                        if (n2 < 0 || n2 > secEnd) n2 = secEnd;
                        string l2 = text.Substring(p, n2 - p).TrimEnd('\r');
                        if (l2.StartsWith("  ") && !l2.StartsWith("   ") && l2.EndsWith(":")) break;
                        p = n2 < secEnd ? n2 + 1 : secEnd;
                    }
                    end = p;
                    return true;
                }
            }
            pos = nl < secEnd ? nl + 1 : secEnd;
        }
        return false;
    }

    private static int FindGroupBlock(string text, string exactName, int searchFrom, int searchTo, out int blockEnd)
    {
        blockEnd = -1;
        int gs = text.IndexOf("\nproxy-groups:\n", StringComparison.Ordinal) + 1;
        int ge = text.IndexOf("\nrule-providers:\n", StringComparison.Ordinal) + 1;
        if (gs <= 0 || ge <= gs) return -1;
        string[] patterns = { "\n- name: " + exactName + "\n", "\n- name: '" + exactName + "'\n", "\n- name: \"" + exactName + "\"\n" };
        int idx = -1;
        foreach (var p in patterns)
        {
            int i = text.IndexOf(p, Math.Max(gs, searchFrom), StringComparison.Ordinal);
            if (i >= 0 && i + p.Length <= ge && (idx < 0 || i < idx)) idx = i + 1; // 指向行首的 '-'
        }
        if (idx < 0) return -1;
        int afterHeader = text.IndexOf('\n', idx) + 1;
        int next = text.IndexOf("\n- name: ", afterHeader, StringComparison.Ordinal);
        blockEnd = next < 0 || next >= ge ? ge : next + 1;
        return idx;
    }

    // ---------------- 文本变换 ----------------

    private static string BuildProviderBlock(string name, bool isFile, string urlOrFile)
    {
        var sb = new StringBuilder();
        sb.Append("  ").Append(name).Append(":\n");
        if (isFile)
        {
            sb.Append("    type: file\n");
            sb.Append("    path: 'proxy_provider/").Append(name).Append(".yaml'\n");
            sb.Append("    override:\n");
            sb.Append("      additional-prefix: '[").Append(name).Append("] '\n");
            sb.Append("      skip-cert-verify: true\n      udp: true\n");
        }
        else
        {
            sb.Append("    type: http\n");
            sb.Append("    url: '").Append(urlOrFile.Replace("'", "''")).Append("'\n");
            sb.Append("    proxy: 订阅更新\n");
            sb.Append("    path: proxy_provider/").Append(name).Append("\n");
            sb.Append("    override:\n");
            sb.Append("      additional-prefix: '[").Append(name).Append("] '\n");
            sb.Append("      skip-cert-verify: true\n      udp: true\n");
            sb.Append("    interval: 28800\n");
            sb.Append("    health-check:\n      enable: true\n      url: https://www.gstatic.com/generate_204\n      interval: 300\n      timeout: 1000\n      tolerance: 100\n      lazy: true\n");
        }
        return sb.ToString();
    }

    private static string UpsertProvider(string text, string name, string block)
    {
        if (FindProviderBlock(text, name, out int s, out int e))
            return text.Substring(0, s) + block + text.Substring(e);
        TryProviderSection(text, out _, out int secEnd);
        if (secEnd > 0 && secEnd < text.Length && !text.Substring(0, secEnd).EndsWith("\n")) block = "\n" + block;
        return text.Insert(secEnd, block);
    }

    private static string RemoveProviderBlock(string text, string name)
    {
        if (FindProviderBlock(text, name, out int s, out int e)) return text.Substring(0, s) + text.Substring(e);
        return text;
    }

    private static string RemoveLineInGroupSection(string text, GroupBlockRange range, string pattern)
    {
        // 删除 proxy-groups 区块里匹配的整行（用于删除节点引用/分组引用）
        string section = text.Substring(range.Start, range.End - range.Start);
        string replaced = Regex.Replace(section, pattern, "");
        return text.Substring(0, range.Start) + replaced + text.Substring(range.End);
    }

    private struct GroupBlockRange { public int Start, End; }
    private static GroupBlockRange GroupsRange(string text)
    {
        int gs = text.IndexOf("\nproxy-groups:\n", StringComparison.Ordinal) + 1;
        int ge = text.IndexOf("\nrule-providers:\n", StringComparison.Ordinal) + 1;
        return new GroupBlockRange { Start = gs, End = ge };
    }

    private static string SetPolicy(string text, List<WeightItem> weights)
    {
        return ConfigService.ReplacePolicyInText(text, weights);
    }

    private static string AddGroupReferences(string text, string name)
    {
        string groupName = "订阅·" + name;
        // 1) 新分组：选择器 + use: [provider]
        if (FindGroupBlock(text, groupName, 0, text.Length, out _) < 0)
        {
            var gr = GroupsRange(text);
            string block = "- name: " + groupName + "\n  icon: /ui/icons/common/Global.svg\n  type: select\n  use:\n  - " + name + "\n";
            if (!text.Substring(0, gr.End).EndsWith("\n")) block = "\n" + block;
            text = text.Insert(gr.End, block);
        }
        // 2) 总模式 末尾加入新分组
        int zb = FindGroupBlock(text, "总模式", 0, text.Length, out int zend);
        if (zb >= 0 && !text.Substring(zb, zend - zb).Contains("- " + groupName + "\n"))
            text = text.Insert(zend, "  - " + groupName + "\n");
        // 3) 智能选择组加入 use: [name]
        int sb = FindGroupBlock(text, "智能选择", 0, text.Length, out int send);
        if (sb >= 0)
        {
            string block = text.Substring(sb, send - sb);
            if (!block.Contains("  - " + name + "\n"))
            {
                if (block.Contains("\n  use:\n")) block = block.Replace("\n  use:\n", "\n  use:\n  - " + name + "\n");
                else
                {
                    int pp = block.IndexOf("\n  policy-priority:", StringComparison.Ordinal);
                    if (pp < 0) pp = block.Length;
                    block = block.Insert(pp, "\n  use:\n  - " + name + "\n");
                }
                text = text.Substring(0, sb) + block + text.Substring(send);
            }
        }
        return text;
    }

    private static string RemoveGroupReferences(string text, string name)
    {
        string groupName = "订阅·" + name;
        // 删除自动创建的分组块
        int gb = FindGroupBlock(text, groupName, 0, text.Length, out int gend);
        if (gb >= 0) text = text.Substring(0, gb) + text.Substring(gend);
        // 删除总模式里的分组引用
        string patGroup = @"(?m)^  - " + Regex.Escape(groupName) + @"\r?\n";
        string patNode = @"(?m)^  - ['""]?\[" + Regex.Escape(name) + @"\][^\r\n]*\r?\n";
        var gr = GroupsRange(text);
        string section = text.Substring(gr.Start, gr.End - gr.Start);
        section = Regex.Replace(section, patGroup, "");
        section = Regex.Replace(section, patNode, "");
        // 删除 use: 列表里的 provider 引用
        var lines = section.Split('\n');
        var kept = new List<string>();
        bool inUse = false;
        foreach (var raw in lines)
        {
            string line = raw.TrimEnd('\r');
            if (line.Trim() == "use:") { inUse = true; kept.Add(raw); continue; }
            if (inUse)
            {
                string t = line.Trim();
                if (t.StartsWith("- "))
                {
                    if (t.Substring(2).Trim() == name) continue;
                    kept.Add(raw); continue;
                }
                inUse = false;
            }
            kept.Add(raw);
        }
        section = string.Join("\n", kept);
        return text.Substring(0, gr.Start) + section + text.Substring(gr.End);
    }

    // ---------------- 来源处理 ----------------

    public static string NormalizeSource(string input)
    {
        string s = (input ?? "").Trim();
        if (s.Length == 0) throw new InvalidOperationException("订阅链接不能为空");
        if (s.StartsWith("clash://", StringComparison.OrdinalIgnoreCase))
        {
            int qi = s.IndexOf('?');
            if (qi < 0) throw new InvalidOperationException("clash:// 链接缺少参数");
            foreach (var kv in s.Substring(qi + 1).Split('&'))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0 && kv.Substring(0, eq).Equals("url", StringComparison.OrdinalIgnoreCase))
                {
                    s = Uri.UnescapeDataString(kv.Substring(eq + 1));
                    break;
                }
            }
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new InvalidOperationException("请输入 http/https 开头的 Clash 订阅链接（或 clash://install-config?url=...）");
        return s;
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !NameRx.IsMatch(name.Trim()))
            throw new InvalidOperationException("订阅名称只能包含中文、字母、数字、空格、点、横线、下划线，长度 1–24，且不能含冒号/引号等 YAML 特殊字符");
    }

    private async Task PreflightUrlAsync(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var cts = new CancellationTokenSource(20000);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"订阅地址返回 HTTP {(int)resp.StatusCode}");
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[512 * 1024];
            int n = 0, r;
            while (n < buf.Length && (r = await stream.ReadAsync(buf.AsMemory(n, buf.Length - n), cts.Token)) > 0) n += r;
            string text = Encoding.UTF8.GetString(buf, 0, n);
            AppLog.Write($"订阅预检 {url}: HTTP {(int)resp.StatusCode}, {n} 字节, hasProxies={text.Contains("proxies:")}, head={text.Substring(0, Math.Min(70, text.Length)).Replace("\n", " ")}");
            if (text.TrimStart().StartsWith("<") || text.Contains("<html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("该地址返回的是网页而不是订阅内容，请检查链接或是否需要登录");
            if (!text.Contains("proxies:") && !text.Contains("proxy-providers:") && !text.Contains("\"proxies\""))
                throw new InvalidOperationException("该链接不是 Clash/Mihomo 格式订阅（机场后台请选择「Clash」订阅链接，而不是通用/v2ray 链接）");
        }
        catch (TaskCanceledException) { throw new InvalidOperationException("订阅地址连接超时"); }
    }

    private static string SlugPath(string name, bool isFile) => Path.Combine(AppPaths.ProviderDir, isFile ? name + ".yaml" : name);

    private Dictionary<string, byte[]> BackupCache(params string[] names)
    {
        var d = new Dictionary<string, byte[]>();
        foreach (var n in names)
        {
            string p = Path.Combine(AppPaths.ProviderDir, n);
            d[p] = File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
        return d;
    }

    private static void RestoreCache(Dictionary<string, byte[]> backup)
    {
        foreach (var kv in backup)
        {
            try
            {
                if (kv.Value == null) { if (File.Exists(kv.Key)) File.Delete(kv.Key); }
                else { Directory.CreateDirectory(Path.GetDirectoryName(kv.Key)!); File.WriteAllBytes(kv.Key, kv.Value); }
            }
            catch { }
        }
    }

    private async Task RestartAndVerifyAsync(string providerName, bool shouldExist, Action<string> progress)
    {
        progress?.Invoke("正在重启内核并校验订阅…");
        if (_kernel.IsRunning) await _kernel.StopAsync();
        await Task.Delay(250);
        await _kernel.StartAsync();
        // HTTP 订阅是内核启动后异步下载的：轮询等待提供者出现并加载到节点（最长约 12 秒）
        ProviderInfo p = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 12000)
        {
            var provs = await _api.GetProxyProvidersAsync();
            p = provs.FirstOrDefault(x => x.Name == providerName);
            if (shouldExist) { if (p != null && p.ProxyCount > 0) break; }
            else { if (p == null || p.ProxyCount == 0) break; }
            await Task.Delay(350);
        }
        if (shouldExist)
        {
            if (p == null) throw new InvalidOperationException($"内核未加载订阅「{providerName}」");
            if (p.ProxyCount <= 0) throw new InvalidOperationException($"订阅「{providerName}」没有可用节点（可能链接失效或返回了空内容）");
            var proxies = await _api.GetProxiesAsync();
            bool inSmart = proxies.TryGetValue("智能选择", out var smart) && smart.All.Any(n => n.Contains(providerName));
            if (!inSmart) throw new InvalidOperationException("新订阅节点未进入「智能选择」策略组");
            progress?.Invoke($"订阅「{providerName}」已加载：{p.ProxyCount} 个节点，已加入智能选择与总模式");
        }
        else if (p != null && p.ProxyCount > 0)
        {
            throw new InvalidOperationException($"删除后内核里仍存在订阅「{providerName}」");
        }
    }

    private async Task RunWithRollbackAsync(string oldText, Dictionary<string, byte[]> cacheBackup, string newText, string providerName, bool shouldExist, Action<string> progress)
    {
        lock (Gate) File.WriteAllText(AppPaths.ConfigPath, newText, Utf8);
        try
        {
            await RestartAndVerifyAsync(providerName, shouldExist, progress);
        }
        catch (Exception ex)
        {
            AppLog.Write($"订阅操作失败，回滚配置: {ex}");
            try
            {
                if (_kernel.IsRunning) await _kernel.StopAsync();
                lock (Gate) File.WriteAllText(AppPaths.ConfigPath, oldText, Utf8);
                RestoreCache(cacheBackup);
                await _kernel.StartAsync();
            }
            catch (Exception rex) { AppLog.Write("订阅回滚失败: " + rex); }
            throw new InvalidOperationException("订阅操作失败，已回滚到操作前配置并重启内核。\n原因：" + ex.Message, ex);
        }
    }

    // ---------------- 对外操作 ----------------

    public async Task AddAsync(string rawName, string source, bool isLocalFile, Action<string> progress = null)
    {
        string name = (rawName ?? "").Trim();
        ValidateName(name);
        string oldText = File.ReadAllText(AppPaths.ConfigPath, Utf8);
        if (GetConfigured(oldText).Any(p => p.Name == name)) throw new InvalidOperationException($"已存在名为「{name}」的订阅，请换一个名称或直接编辑它");

        string url = "", fileSrc = "";
        byte[] fileBytes = null;
        if (isLocalFile)
        {
            fileSrc = (source ?? "").Trim().Trim('"');
            if (!File.Exists(fileSrc)) throw new InvalidOperationException("找不到本地配置文件: " + fileSrc);
            fileBytes = File.ReadAllBytes(fileSrc);
            string cfg = Encoding.UTF8.GetString(fileBytes);
            if (!cfg.Contains("proxies:")) throw new InvalidOperationException("本地文件不是 Clash/Mihomo 配置（缺少 proxies:）");
        }
        else
        {
            progress?.Invoke("正在验证订阅地址…");
            url = NormalizeSource(source);
            await PreflightUrlAsync(url);
        }

        string cachePath = SlugPath(name, isLocalFile);
        var backup = BackupCache(Path.GetFileName(cachePath));
        string newText = oldText;
        newText = UpsertProvider(newText, name, BuildProviderBlock(name, isLocalFile, isLocalFile ? fileSrc : url));
        newText = AddGroupReferences(newText, name);
        var weights = ConfigService.ParseWeightsFromText(newText);
        weights.RemoveAll(w => w.Name == name);
        weights.Add(new WeightItem { Name = name, Factor = 1.0 });
        newText = SetPolicy(newText, weights);
        Directory.CreateDirectory(AppPaths.ProviderDir);
        if (isLocalFile)
        {
            string dst = Path.Combine(AppPaths.ProviderDir, name + ".yaml");
            // 规范化保存为 UTF-8（文件提供者直接读取该副本）
            File.WriteAllBytes(dst, fileBytes);
        }
        else if (File.Exists(cachePath)) File.Delete(cachePath);

        await RunWithRollbackAsync(oldText, backup, newText, name, true, progress);
        AppLog.Write($"已添加订阅 {name} ({(isLocalFile ? "本地文件" : "链接")})");
    }

    public async Task UpdateAsync(string name, string source, bool isLocalFile, Action<string> progress = null)
    {
        ValidateName(name);
        string oldText = File.ReadAllText(AppPaths.ConfigPath, Utf8);
        var cfg = GetConfigured(oldText).FirstOrDefault(p => p.Name == name);
        if (cfg == null) throw new InvalidOperationException("找不到订阅: " + name);
        string url = "", fileSrc = ""; byte[] fileBytes = null;
        if (isLocalFile)
        {
            fileSrc = (source ?? "").Trim().Trim('"');
            if (!File.Exists(fileSrc)) throw new InvalidOperationException("找不到本地配置文件: " + fileSrc);
            fileBytes = File.ReadAllBytes(fileSrc);
            if (!Encoding.UTF8.GetString(fileBytes).Contains("proxies:")) throw new InvalidOperationException("本地文件不是 Clash/Mihomo 配置（缺少 proxies:）");
        }
        else
        {
            progress?.Invoke("正在验证新订阅地址…");
            url = NormalizeSource(source);
            await PreflightUrlAsync(url);
        }
        string oldCacheRel = cfg.Path ?? "";
        string oldCache = Path.GetFileName(oldCacheRel.Replace('/', Path.DirectorySeparatorChar));
        var backup = BackupCache(oldCache, name, name + ".yaml");

        string newText = ReplaceProviderBlock(oldText, name, BuildProviderBlock(name, isLocalFile, isLocalFile ? fileSrc : url));
        // 确保分组引用仍然完整（例如导入旧配置时可能缺少）
        newText = AddGroupReferences(newText, name);
        if (isLocalFile)
        {
            File.WriteAllBytes(Path.Combine(AppPaths.ProviderDir, name + ".yaml"), fileBytes);
            // 从 http → file 时删除旧缓存文件
            if (!string.IsNullOrEmpty(oldCache) && oldCache != name + ".yaml") try { File.Delete(Path.Combine(AppPaths.ProviderDir, oldCache)); } catch { }
        }
        else
        {
            try { File.Delete(Path.Combine(AppPaths.ProviderDir, name)); } catch { }
            if (!string.IsNullOrEmpty(oldCache) && oldCache != name)
            {
                try { string oldPath = Path.Combine(AppPaths.ProviderDir, oldCache); if (File.Exists(oldPath)) File.Delete(oldPath); } catch { }
            }
        }
        await RunWithRollbackAsync(oldText, backup, newText, name, true, progress);
        AppLog.Write($"已更新订阅 {name}");
    }

    private static string ReplaceProviderBlock(string text, string name, string block)
    {
        if (FindProviderBlock(text, name, out int s, out int e)) return text.Substring(0, s) + block + text.Substring(e);
        return text;
    }

    public async Task DeleteAsync(string name, Action<string> progress = null)
    {
        ValidateName(name);
        string oldText = File.ReadAllText(AppPaths.ConfigPath, Utf8);
        var cfg = GetConfigured(oldText).FirstOrDefault(p => p.Name == name);
        if (cfg == null) throw new InvalidOperationException("找不到订阅: " + name);
        string oldCache = Path.GetFileName((cfg.Path ?? "").Replace('/', Path.DirectorySeparatorChar));
        var backup = BackupCache(oldCache, name, name + ".yaml");

        string newText = oldText;
        newText = RemoveProviderBlock(newText, name);
        newText = RemoveGroupReferences(newText, name);
        var weights = ConfigService.ParseWeightsFromText(newText);
        weights.RemoveAll(w => w.Name == name);
        if (weights.Count > 0) newText = SetPolicy(newText, weights);
        try { foreach (var p in new[] { name, name + ".yaml", oldCache }) if (!string.IsNullOrEmpty(p)) { string f = Path.Combine(AppPaths.ProviderDir, p); if (File.Exists(f)) File.Delete(f); } } catch { }

        await RunWithRollbackAsync(oldText, backup, newText, name, false, progress);
        AppLog.Write($"已删除订阅 {name}");
    }

    public async Task<string> HealthCheckAsync(string name, string url)
    {
        await _api.HealthCheckProxyProviderAsync(name, url, 5000);
        return $"已触发「{name}」节点测速";
    }
}
