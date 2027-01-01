using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace BoxProxyPC.Services;

public class ProxyInfo
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Now { get; set; } = "";
    public string Icon { get; set; } = "";
    public List<string> All { get; set; } = new();
    public bool Alive { get; set; }
    public int Delay { get; set; }
    public bool Hidden { get; set; }
    public bool IsGroup { get; set; }
}

public class RuleInfo
{
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public string Proxy { get; set; } = "";
}

public class ProviderInfo
{
    public string Name { get; set; } = "";
    public string VehicleType { get; set; } = "";
    public string Type { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public int RuleCount { get; set; }
    public string Behavior { get; set; } = "";
    public int ProxyCount { get; set; }
    public string SubscriptionName { get; set; } = "";
    public long Upload { get; set; }
    public long Download { get; set; }
    public long Total { get; set; }
    public long Expire { get; set; }
    public long Used => Upload + Download;
    public long Remaining => Total > 0 ? Math.Max(0, Total - Used) : 0;
    public bool HasQuota => Total > 0;
    public List<string> ProxyNames { get; set; } = new();
}

public class ConnectionInfo
{
    public string Id { get; set; } = "";
    public string Host { get; set; } = "";
    public string Network { get; set; } = "";
    public string Type { get; set; } = "";
    public string Rule { get; set; } = "";
    public string RulePayload { get; set; } = "";
    public string Chains { get; set; } = "";
    public string ExitNode { get; set; } = ""; // mihomo chains 原始顺序第一个元素 = 实际承载节点
    public string EntryGroup { get; set; } = ""; // mihomo chains 原始顺序最后一个元素 = 入口路由分组（如 漏网之鱼 / Microsoft）
    public long Upload { get; set; }
    public long Download { get; set; }
    public DateTime StartTime { get; set; }
    public string Process { get; set; } = "";
    public string DestIp { get; set; } = "";
    public int DestPort { get; set; }
    public string DurationText => StartTime == default ? "-" : FormatDuration(DateTime.Now - StartTime);
    public string TrafficText => AppPaths.FormatBytes(Upload + Download);
    private static string FormatDuration(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
}

public class ConnectionsSnapshot
{
    public List<ConnectionInfo> Items { get; set; } = new();
    public long DownloadTotal { get; set; }
    public long UploadTotal { get; set; }
}

public class TrafficSample { public long Up { get; set; } public long Down { get; set; } }
public class LogEntry { public string Level { get; set; } = ""; public string Payload { get; set; } = ""; public DateTime Time { get; set; } = DateTime.Now; }

/// <summary>mihomo 外部控制 API（127.0.0.1:9090）客户端。</summary>
public class MihomoApi
{
    public const string BaseUrl = "http://127.0.0.1:9090/";
    private readonly HttpClient _http;
    private readonly HttpClient _streamHttp;

    public MihomoApi()
    {
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(25) };
        _streamHttp = new HttpClient { BaseAddress = new Uri(BaseUrl), Timeout = Timeout.InfiniteTimeSpan };
    }

    private static string Esc(string s) => Uri.EscapeDataString(s);
    private static string GetStr(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static long GetLong(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l) ? l : 0;
    private static bool GetBool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public async Task<bool> PingAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(1800);
            using var resp = await _http.GetAsync("version", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<string> GetVersionAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await _http.GetStringAsync("version"));
            return GetStr(doc.RootElement, "version");
        }
        catch { return ""; }
    }

    public async Task<Dictionary<string, ProxyInfo>> GetProxiesAsync()
    {
        var result = new Dictionary<string, ProxyInfo>();
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("proxies"));
        foreach (var p in doc.RootElement.GetProperty("proxies").EnumerateObject())
        {
            var v = p.Value;
            var info = new ProxyInfo
            {
                Name = p.Name,
                Type = GetStr(v, "type"),
                Now = GetStr(v, "now"),
                Icon = GetStr(v, "icon"),
                Alive = GetBool(v, "alive"),
                Hidden = GetBool(v, "hidden")
            };
            if (v.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Array)
                foreach (var a in all.EnumerateArray()) if (a.ValueKind == JsonValueKind.String) info.All.Add(a.GetString()!);
            if (v.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in hist.EnumerateArray())
                {
                    if (h.TryGetProperty("delay", out var d) && d.TryGetInt32(out int delay)) info.Delay = delay;
                }
            }
            info.IsGroup = info.All.Count > 0 || IsGroupType(info.Type);
            if (!info.IsGroup && info.Delay <= 0 && info.Alive) info.Delay = info.Delay;
            result[p.Name] = info;
        }
        return result;
    }

    public static bool IsGroupType(string type) => type is "Selector" or "URLTest" or "Fallback" or "LoadBalance" or "Smart" or "Relay" or "Compatible" or "Pass" or "RejectDrop";

    public async Task<ProxyInfo> GetProxyAsync(string name)
    {
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("proxies/" + Esc(name)));
        var v = doc.RootElement;
        var info = new ProxyInfo { Name = GetStr(v, "name"), Type = GetStr(v, "type"), Now = GetStr(v, "now"), Alive = GetBool(v, "alive") };
        if (v.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach (var a in all.EnumerateArray()) if (a.ValueKind == JsonValueKind.String) info.All.Add(a.GetString()!);
        info.IsGroup = info.All.Count > 0 || IsGroupType(info.Type);
        return info;
    }

    public async Task<List<ProxyInfo>> GetGroupsAsync()
    {
        var all = await GetProxiesAsync();
        return all.Values.Where(p => p.IsGroup && !p.Hidden && p.Type != "Compatible" && p.Type != "Pass" && p.Type != "RejectDrop" && p.Type != "Relay").ToList();
    }

    public async Task SelectProxyAsync(string group, string proxyName)
    {
        var content = new StringContent(JsonSerializer.Serialize(new { name = proxyName }), Encoding.UTF8, "application/json");
        using var resp = await _http.PutAsync("proxies/" + Esc(group), content);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"切换失败: HTTP {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    public async Task<(bool Ok, int Delay, string Error)> GetDelayAsync(string name, string url, int timeoutMs = 5000, bool group = false)
    {
        try
        {
            string path = (group ? "group/" : "proxies/") + Esc(name) + $"/delay?url={Esc(url)}&timeout={timeoutMs}";
            using var resp = await _http.GetAsync(path);
            string body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                try
                {
                    using var ed = JsonDocument.Parse(body);
                    return (false, -1, GetStr(ed.RootElement, "message"));
                }
                catch { return (false, -1, $"HTTP {(int)resp.StatusCode}"); }
            }
            using var doc = JsonDocument.Parse(body);
            int delay = doc.RootElement.TryGetProperty("delay", out var d) && d.TryGetInt32(out int x) ? x : -1;
            return delay > 0 ? (true, delay, "") : (false, -1, "超时");
        }
        catch (TaskCanceledException) { return (false, -1, "超时"); }
        catch (Exception ex) { return (false, -1, ex.Message); }
    }

    public async Task<List<RuleInfo>> GetRulesAsync()
    {
        var list = new List<RuleInfo>();
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("rules"));
        foreach (var r in doc.RootElement.GetProperty("rules").EnumerateArray())
            list.Add(new RuleInfo { Type = GetStr(r, "type"), Payload = GetStr(r, "payload"), Proxy = GetStr(r, "proxy") });
        return list;
    }

    public async Task HealthCheckProxyProviderAsync(string name, string url, int timeoutMs = 5000)
    {
        using var resp = await _http.GetAsync($"providers/proxies/{Esc(name)}/healthcheck?url={Esc(url)}&timeout={timeoutMs}");
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"订阅测速失败: HTTP {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    public async Task<List<ProviderInfo>> GetRuleProvidersAsync()
    {
        var list = new List<ProviderInfo>();
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("providers/rules"));
        foreach (var p in doc.RootElement.GetProperty("providers").EnumerateObject())
        {
            var v = p.Value;
            list.Add(new ProviderInfo
            {
                Name = p.Name, Behavior = GetStr(v, "behavior"), Type = GetStr(v, "type"),
                VehicleType = GetStr(v, "vehicleType"), UpdatedAt = GetStr(v, "updatedAt"), RuleCount = (int)GetLong(v, "ruleCount")
            });
        }
        return list;
    }

    public async Task<List<ProviderInfo>> GetProxyProvidersAsync()
    {
        var list = new List<ProviderInfo>();
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("providers/proxies"));
        foreach (var p in doc.RootElement.GetProperty("providers").EnumerateObject())
        {
            var v = p.Value;
            // /providers/proxies 同时也返回由规则集注入的 Compatible 占位提供者，只保留真正的 HTTP/File 订阅源
            string vt = GetStr(v, "vehicleType");
            if (!vt.Equals("HTTP", StringComparison.OrdinalIgnoreCase) && !vt.Equals("File", StringComparison.OrdinalIgnoreCase)) continue;
            int count = 0;
            var proxyNames = new List<string>();
            if (v.TryGetProperty("proxies", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                count = arr.GetArrayLength();
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        string pn = GetStr(item, "name");
                        if (!string.IsNullOrEmpty(pn)) proxyNames.Add(pn);
                    }
                    else if (item.ValueKind == JsonValueKind.String) proxyNames.Add(item.GetString());
                }
            }
            string subName = "";
            long up = 0, down = 0, total = 0, expire = 0;
            if (v.TryGetProperty("subscriptionInfo", out var si) && si.ValueKind == JsonValueKind.Object)
            {
                subName = GetStr(si, "Name");
                up = GetLong(si, "Upload"); down = GetLong(si, "Download");
                total = GetLong(si, "Total"); expire = GetLong(si, "Expire");
            }
            list.Add(new ProviderInfo
            {
                Name = p.Name, VehicleType = GetStr(v, "vehicleType"), Type = GetStr(v, "type"),
                UpdatedAt = GetStr(v, "updatedAt"), ProxyCount = count, SubscriptionName = subName,
                Upload = up, Download = down, Total = total, Expire = expire, ProxyNames = proxyNames
            });
        }
        return list;
    }

    public async Task UpdateProxyProviderAsync(string name)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, "providers/proxies/" + Esc(name));
        using var resp = await _http.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"更新 {name} 失败: HTTP {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    public async Task SetModeAsync(string mode)
    {
        var content = new StringContent(JsonSerializer.Serialize(new { mode }), Encoding.UTF8, "application/json");
        using var resp = await _http.PatchAsync("configs", content);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"切换模式失败: HTTP {(int)resp.StatusCode}");
    }

    public async Task<bool> GetTunEnabledAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await _http.GetStringAsync("configs"));
            return doc.RootElement.TryGetProperty("tun", out var t) && t.TryGetProperty("enable", out var e) && e.ValueKind == JsonValueKind.True;
        }
        catch { return false; }
    }

    public async Task<string> GetModeAsync()
    {
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("configs"));
        return GetStr(doc.RootElement, "mode");
    }

    public async Task PatchConfigAsync(object body)
    {
        var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var resp = await _http.PatchAsync("configs", content);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"修改配置失败: HTTP {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    public async Task<ConnectionsSnapshot> GetConnectionsAsync()
    {
        var snap = new ConnectionsSnapshot();
        using var doc = JsonDocument.Parse(await _http.GetStringAsync("connections"));
        if (doc.RootElement.TryGetProperty("downloadTotal", out var dt) && dt.TryGetInt64(out long d)) snap.DownloadTotal = d;
        if (doc.RootElement.TryGetProperty("uploadTotal", out var ut) && ut.TryGetInt64(out long u)) snap.UploadTotal = u;
        if (!doc.RootElement.TryGetProperty("connections", out var arr) || arr.ValueKind != JsonValueKind.Array) return snap;
        foreach (var c in arr.EnumerateArray())
        {
            var ci = new ConnectionInfo
            {
                Id = GetStr(c, "id"), Upload = GetLong(c, "upload"), Download = GetLong(c, "download"),
                Rule = GetStr(c, "rule"), RulePayload = GetStr(c, "rulePayload")
            };
            if (c.TryGetProperty("metadata", out var md) && md.ValueKind == JsonValueKind.Object)
            {
                ci.Host = GetStr(md, "host");
                ci.Network = GetStr(md, "network");
                ci.Type = GetStr(md, "type");
                ci.DestIp = GetStr(md, "destinationIP");
                ci.DestPort = (int)GetLong(md, "destinationPort");
                ci.Process = GetStr(md, "processPath");
                if (string.IsNullOrEmpty(ci.Host)) ci.Host = ci.DestIp;
            }
            if (c.TryGetProperty("chains", out var ch) && ch.ValueKind == JsonValueKind.Array)
            {
                var raw = new List<string>();
                foreach (var x in ch.EnumerateArray()) if (x.ValueKind == JsonValueKind.String) raw.Add(x.GetString()!);
                // mihomo 原始 chains：[实际承载节点, 策略组..., 入口规则目标]；显示时反转成 入口 → ... → 节点，同时单独保存真实节点
                if (raw.Count > 0) { ci.ExitNode = raw[0]; ci.EntryGroup = raw[raw.Count - 1]; }
                var parts = new List<string>(raw);
                parts.Reverse();
                ci.Chains = string.Join(" → ", parts);
            }
            string start = GetStr(c, "start");
            if (DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime st))
                ci.StartTime = st.ToLocalTime();
            snap.Items.Add(ci);
        }
        snap.Items.Sort((a, b) => (b.Upload + b.Download).CompareTo(a.Upload + a.Download));
        return snap;
    }

    public async Task CloseAllConnectionsAsync()
    {
        using var resp = await _http.DeleteAsync("connections");
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"关闭连接失败: HTTP {(int)resp.StatusCode}");
    }

    public async Task<long> GetMemoryAsync()
    {
        try
        {
            // 某些 mihomo 版本的 /memory 会连续输出多个 JSON 对象；只取第一个可解析对象
            string text = await _http.GetStringAsync("memory");
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (!t.StartsWith("{")) continue;
                try { using var doc = JsonDocument.Parse(t); return GetLong(doc.RootElement, "inuse"); } catch { }
            }
            return 0;
        }
        catch { return 0; }
    }

    public async Task StreamTrafficAsync(Action<TrafficSample> onSample, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "traffic");
            using var resp = await _streamHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (!ct.IsCancellationRequested)
            {
                string line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (line.Length == 0) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    onSample(new TrafficSample { Up = GetLong(doc.RootElement, "up"), Down = GetLong(doc.RootElement, "down") });
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) AppLog.Write("流量流中断: " + ex.Message); }
    }

    public async Task StreamLogsAsync(Action<LogEntry> onLog, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "logs?level=info");
            using var resp = await _streamHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (!ct.IsCancellationRequested)
            {
                string line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (!line.StartsWith("data:")) continue;
                string payload = line.Substring(5).Trim();
                if (payload.Length == 0) continue;
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    onLog(new LogEntry { Level = GetStr(doc.RootElement, "type"), Payload = GetStr(doc.RootElement, "payload"), Time = DateTime.Now });
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) AppLog.Write("日志流中断: " + ex.Message); }
    }
}
