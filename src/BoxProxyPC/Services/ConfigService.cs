using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace BoxProxyPC.Services;

public class WeightItem
{
    public string Name { get; set; } = "";
    public double Factor { get; set; } = 1.0;
    public override string ToString() => $"{Name}:{Factor:0.0#}";
}

/// <summary>直接编辑 core/config.yaml 中 Smart 组 policy-priority 与少量顶层开关（保留原始文本格式）。</summary>
public static class ConfigService
{
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    public static readonly string[] DefaultProviders = { "樱京云", "赔钱", "三毛", "一元", "便宜机场" };

    public static string ReadText()
    {
        lock (Gate) return File.ReadAllText(AppPaths.ConfigPath, Utf8);
    }

    private static void WriteText(string text)
    {
        string tmp = AppPaths.ConfigPath + ".tmp";
        File.WriteAllText(tmp, text, Utf8);
        File.Copy(tmp, AppPaths.ConfigPath, true);
        File.Delete(tmp);
    }

    private static string FindSmartBlock(string text, out int blockStart, out int blockLen)
    {
        blockStart = text.IndexOf("\n- name: 智能选择\n", StringComparison.Ordinal);
        if (blockStart < 0)
        {
            blockStart = text.IndexOf("- name: 智能选择\n", StringComparison.Ordinal);
            if (blockStart < 0) throw new InvalidOperationException("config.yaml 中未找到「智能选择」策略组");
        }
        int contentStart = text.IndexOf("- name: 智能选择", blockStart, StringComparison.Ordinal);
        int next = text.IndexOf("\n- name: ", contentStart + 5, StringComparison.Ordinal);
        if (next < 0) next = text.Length;
        blockLen = next - blockStart;
        return text.Substring(blockStart, blockLen);
    }

    public static List<WeightItem> ReadWeights() => ParseWeightsFromText(ReadText());

    public static List<WeightItem> ParseWeightsFromText(string text)
    {
        string block = FindSmartBlock(text, out _, out _);
        var m = Regex.Match(block, @"(?m)^[ \t]*policy-priority:[ \t]*(.*)$");
        var list = new List<WeightItem>();
        if (m.Success)
        {
            foreach (Match mm in Regex.Matches(m.Groups[1].Value, @"\\?\[([^\]\\]+)\\?\]:\s*([0-9]*\.?[0-9]+)"))
            {
                if (double.TryParse(mm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double f))
                    list.Add(new WeightItem { Name = mm.Groups[1].Value.Trim(), Factor = f });
            }
        }
        return list;
    }

    /// <summary>在内存中的配置文本里替换 policy-priority 行（供订阅管理批量改写时使用）。</summary>
    public static string ReplacePolicyInText(string text, IEnumerable<WeightItem> items)
    {
        string block = FindSmartBlock(text, out int start, out int len);
        if (!Regex.IsMatch(block, @"(?m)^[ \t]*policy-priority:"))
            throw new InvalidOperationException("「智能选择」组里没有 policy-priority 行");
        string newLine = "  policy-priority: " + BuildPolicyPriority(items);
        string newBlock = Regex.Replace(block, @"(?m)^[ \t]*policy-priority:.*$", _ => newLine);
        return text.Substring(0, start) + newBlock + text.Substring(start + len);
    }

    public static string BuildPolicyPriority(IEnumerable<WeightItem> items)
    {
        return string.Join(";", items.Select(w =>
            $@"\[{w.Name}\]:{Math.Clamp(w.Factor, 0.1, 10.0).ToString("0.0#", CultureInfo.InvariantCulture)}"));
    }

    public static void SaveWeights(IEnumerable<WeightItem> items)
    {
        lock (Gate)
        {
            string text = File.ReadAllText(AppPaths.ConfigPath, Utf8);
            string block = FindSmartBlock(text, out int start, out int len);
            if (!Regex.IsMatch(block, @"(?m)^[ \t]*policy-priority:"))
                throw new InvalidOperationException("「智能选择」组里没有 policy-priority 行");
            string newLine = "  policy-priority: " + BuildPolicyPriority(items);
            string newBlock = Regex.Replace(block, @"(?m)^[ \t]*policy-priority:.*$", _ => newLine);
            text = text.Substring(0, start) + newBlock + text.Substring(start + len);
            WriteText(text);
        }
    }

    public static bool ReadTunEnabled()
    {
        string text = ReadText();
        int start = text.IndexOf("\ntun:\n", StringComparison.Ordinal);
        if (start < 0) return false;
        int content = start + 1;
        int next = NextTopLevelIndex(text, content);
        string block = text.Substring(content, next - content);
        var m = Regex.Match(block, @"(?m)^[ \t]+enable:\s*(true|false)");
        return m.Success && m.Groups[1].Value == "true";
    }

    private static int NextTopLevelIndex(string text, int from)
    {
        int pos = from;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0) return text.Length;
            string line = text.Substring(pos, nl - pos);
            if (line.Length > 0 && line[0] != ' ' && line[0] != '\t' && line[0] != '#') return pos;
            pos = nl + 1;
        }
        return text.Length;
    }

    /// <summary>写入/移除顶层 tun 配置。只在以管理员运行且用户开启 TUN 时 enable=true；退出与普通启动时写 false，避免下次无管理员权限时内核启动失败。</summary>
    public static void SetTunEnabled(bool enable)
    {
        lock (Gate)
        {
            string text = File.ReadAllText(AppPaths.ConfigPath, Utf8);
            string block = "tun:\n  enable: " + (enable ? "true" : "false") + "\n  stack: mixed\n  auto-route: true\n  auto-detect-interface: true\n  strict-route: false\n  dns-hijack:\n    - any:53\n    - tcp://any:53\n";
            int start = text.IndexOf("\ntun:\n", StringComparison.Ordinal);
            if (start < 0 && !enable) return; // 没有 tun 块且目标为关闭：mihomo 默认就是关闭，无需写盘
            if (start >= 0)
            {
                int curEnd = NextTopLevelIndex(text, start + 1 + 4);
                string curBlock = text.Substring(start + 1, curEnd - start - 1);
                if (curBlock.Contains("enable: " + (enable ? "true" : "false")) && curBlock.Contains("stack: mixed") && curBlock.Contains("auto-route: true") && curBlock.Contains("auto-detect-interface: true")) return; // 已是目标状态，不重复写盘
            }
            if (start >= 0)
            {
                int content = start + 1;
                int next = NextTopLevelIndex(text, content + block.Length > text.Length ? text.Length : content + 6);
                text = text.Substring(0, content) + block + text.Substring(next);
            }
            else
            {
                int idx = text.IndexOf("\ndns:\n", StringComparison.Ordinal);
                if (idx < 0) idx = text.IndexOf("\nproxies:\n", StringComparison.Ordinal);
                if (idx < 0) idx = text.IndexOf("\nproxy-groups:\n", StringComparison.Ordinal);
                if (idx < 0) throw new InvalidOperationException("config.yaml 中找不到可插入 tun 配置的位置");
                text = text.Insert(idx + 1, block);
            }
            WriteText(text);
        }
    }

    public static bool ReadAllowLan()
    {
        string text = ReadText();
        var m = Regex.Match(text, @"(?m)^allow-lan:\s*(true|false)");
        return m.Success && m.Groups[1].Value == "true";
    }

    public static void SetAllowLan(bool on)
    {
        lock (Gate)
        {
            string text = File.ReadAllText(AppPaths.ConfigPath, Utf8);
            text = Regex.Replace(text, @"(?m)^allow-lan:\s*(true|false)", "allow-lan: " + (on ? "true" : "false"));
            WriteText(text);
        }
    }

    public static string ReadLogLevel()
    {
        var m = Regex.Match(ReadText(), @"(?m)^log-level:\s*(\S+)");
        return m.Success ? m.Groups[1].Value : "info";
    }

    public static void SetLogLevel(string level)
    {
        lock (Gate)
        {
            string text = File.ReadAllText(AppPaths.ConfigPath, Utf8);
            text = Regex.Replace(text, @"(?m)^log-level:\s*\S+", "log-level: " + level);
            WriteText(text);
        }
    }

    /// <summary>启动内核前的兜底修正：API 仅本机监听、日志级别 info、allow-lan 与设置一致。</summary>
    public static bool EnsureAppReady(bool allowLan)
    {
        lock (Gate)
        {
            string text = File.ReadAllText(AppPaths.ConfigPath, Utf8);
            string before = text;
            text = Regex.Replace(text, @"(?m)^external-controller:\s*0\.0\.0\.0:9090", "external-controller: 127.0.0.1:9090");
            if (Regex.IsMatch(text, @"(?m)^log-level:\s*silent")) text = Regex.Replace(text, @"(?m)^log-level:\s*\S+", "log-level: info");
            text = Regex.Replace(text, @"(?m)^allow-lan:\s*(true|false)", "allow-lan: " + (allowLan ? "true" : "false"));
            if (text != before) { WriteText(text); return true; }
            return false;
        }
    }
}
