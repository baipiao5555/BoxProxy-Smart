using System.Text;

namespace BoxProxyPC.Services;

/// <summary>运行日志共享缓冲（内核 stdout/stderr 与内核日志流），供日志页实时显示。</summary>
public static class LogStore
{
    private static readonly object Gate = new();
    private static readonly List<string> Lines = new();
    private const int MaxLines = 1200;
    public static event Action<string> Added;

    public static void Add(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        string stamped = $"[{DateTime.Now:HH:mm:ss}] {line}";
        lock (Gate)
        {
            Lines.Add(stamped);
            while (Lines.Count > MaxLines) Lines.RemoveAt(0);
        }
        try { Added?.Invoke(stamped); } catch { }
    }

    public static string Dump()
    {
        lock (Gate) return string.Join("\r\n", Lines);
    }

    public static void Clear()
    {
        lock (Gate) Lines.Clear();
    }
}
