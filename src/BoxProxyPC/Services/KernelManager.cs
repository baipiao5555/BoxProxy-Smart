using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;

namespace BoxProxyPC.Services;

/// <summary>托管 mihomo Smart 子进程：静默启动（无控制台窗口）、日志落盘、API 就绪检测、停止/重启。</summary>
public class KernelManager
{
    private readonly MihomoApi _api;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _logGate = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    private Process _proc;
    private volatile bool _stopping;

    public bool IsRunning { get; private set; }
    public bool IsExternal { get; private set; }
    public DateTime StartedAt { get; private set; }
    public string KernelVersion { get; set; } = "";
    public event Action StateChanged;
    public event Action<string> Output;

    public KernelManager(MihomoApi api) { _api = api; }

    public string KernelLogPath => Path.Combine(AppPaths.LogsDir, "kernel.log");

    public void AppendKernelLog(string line)
    {
        try
        {
            lock (_logGate)
            {
                Directory.CreateDirectory(AppPaths.LogsDir);
                var fi = new FileInfo(KernelLogPath);
                if (fi.Exists && fi.Length > 5 * 1024 * 1024)
                {
                    string old = KernelLogPath + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(KernelLogPath, old);
                }
                File.AppendAllText(KernelLogPath, line + "\r\n", Utf8);
            }
        }
        catch { }
        try { Output?.Invoke(line); } catch { }
    }

    public string TailKernelLog(int lines = 8)
    {
        try
        {
            if (!File.Exists(KernelLogPath)) return "";
            var all = File.ReadAllLines(KernelLogPath, Utf8);
            return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return ""; }
    }

    /// <summary>快速判断 127.0.0.1:9090 是否已有监听（读系统 TCP 监听表，毫秒级；避免对空端口发 HTTP 造成 2–3 秒等待）。</summary>
    public static bool IsApiPortListening()
    {
        try
        {
            foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                if (ep.Port == 9090 && (ep.Address.Equals(System.Net.IPAddress.Loopback) || ep.Address.Equals(System.Net.IPAddress.Any) || ep.Address.Equals(System.Net.IPAddress.IPv6Loopback) || ep.Address.Equals(System.Net.IPAddress.IPv6Any))) return true;
        }
        catch { }
        return false;
    }

    public async Task StartAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (IsRunning && !IsExternal) return;
            string ver = "";
            if (IsApiPortListening()) ver = await _api.GetVersionAsync();
            if (!string.IsNullOrEmpty(ver))
            {
                // 端口上已经有内核在跑（可能是我们上次未退出的子进程），直接接管而不是重复启动
                IsExternal = _proc == null;
                IsRunning = true; StartedAt = DateTime.Now; KernelVersion = ver;
                StateChanged?.Invoke();
                return;
            }
            if (!File.Exists(AppPaths.CoreExe)) throw new InvalidOperationException("找不到内核文件: " + AppPaths.CoreExe);
            if (!File.Exists(AppPaths.ConfigPath)) throw new InvalidOperationException("找不到配置文件: " + AppPaths.ConfigPath);

            _stopping = false;
            var psi = new ProcessStartInfo
            {
                FileName = AppPaths.CoreExe,
                WorkingDirectory = AppPaths.CoreDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Utf8,
                StandardErrorEncoding = Utf8
            };
            psi.ArgumentList.Add("-d"); psi.ArgumentList.Add(AppPaths.CoreDir);
            psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(AppPaths.ConfigPath);

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) AppendKernelLog(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendKernelLog(e.Data); };
            p.Exited += (_, _) =>
            {
                if (_stopping || !ReferenceEquals(_proc, p)) return;
                IsRunning = false;
                StateChanged?.Invoke();
            };
            AppendKernelLog($"[BoxProxyPC] 启动内核: {AppPaths.CoreExe} -d \"{AppPaths.CoreDir}\" -f \"{AppPaths.ConfigPath}\"");
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _proc = p;
            IsExternal = false;

            bool ok = false;
            var waitSw = Stopwatch.StartNew();
            // 先快速轮询端口监听表（50ms 一次），确认开始监听后再发一次 HTTP /version；内核通常 150–250ms 就绪
            for (int i = 0; i < 400; i++) // 最多约 20 秒
            {
                if (p.HasExited) break;
                if (IsApiPortListening() && await _api.PingAsync()) { ok = true; break; }
                await Task.Delay(50);
            }
            if (!ok)
            {
                string tail = TailKernelLog(10);
                try { if (!p.HasExited) p.Kill(true); } catch { }
                _proc = null; IsRunning = false;
                throw new InvalidOperationException("Smart 内核启动失败（API 24 秒内未就绪）。\n" + tail);
            }
            KernelVersion = await _api.GetVersionAsync();
            IsRunning = true;
            StartedAt = DateTime.Now;
            AppendKernelLog($"[BoxProxyPC] 内核就绪: {KernelVersion} (PID {p.Id})，启动检测耗时 {waitSw.ElapsedMilliseconds}ms");
            StateChanged?.Invoke();
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (IsExternal && _proc == null)
            {
                IsRunning = false; IsExternal = false; StateChanged?.Invoke(); return;
            }
            _stopping = true;
            var p = _proc;
            _proc = null;
            IsRunning = false;
            if (p != null)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill(entireProcessTree: true);
                        using var cts = new CancellationTokenSource(6000);
                        await p.WaitForExitAsync(cts.Token);
                    }
                }
                catch (Exception ex) { AppLog.Write("停止内核异常: " + ex.Message); }
                try { p.Dispose(); } catch { }
            }
            AppendKernelLog("[BoxProxyPC] 内核已停止");
            StateChanged?.Invoke();
        }
        finally { _gate.Release(); }
    }

    public async Task RestartAsync()
    {
        await StopAsync();
        await Task.Delay(150);
        await StartAsync();
    }
}
