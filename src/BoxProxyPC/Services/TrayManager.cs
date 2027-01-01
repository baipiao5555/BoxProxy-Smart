using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace BoxProxyPC.Services;

/// <summary>原生 Win32 托盘图标（Shell_NotifyIconW + 隐藏消息窗口）：注册结果写日志、支持资源管理器重启后自动补回、右键原生弹出菜单。</summary>
public class TrayManager : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAY = WM_APP + 0x101;
    private const int WM_NULL = 0x0000;
    private const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
    private const int NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10;
    private const int NIIF_INFO = 0x1;
    private const int IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10, IDI_APPLICATION = 32512;
    private const int MF_STRING = 0x0, MF_SEPARATOR = 0x800, MF_POPUP = 0x10, MF_CHECKED = 0x8;
    private const int TPM_RETURNCMD = 0x0100, TPM_RIGHTBUTTON = 0x0002, TPM_NONOTIFY = 0x0080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hinst, string lpszName, int uType, int cxDesired, int cyDesired, int fuLoad);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr LoadIcon(IntPtr hInstance, int lpIconName);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, int uFlags, IntPtr uIDNewItem, string lpNewItem);
    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr hMenu, int uItem, int fByPos);
    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, int uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegisterWindowMessageW(string lpString);

    private readonly int _taskbarCreatedMsg;
    private readonly HwndSource _source;
    private readonly IntPtr _hwnd;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private readonly int _uID = 1;
    private bool _registered;
    private bool _disposed;
    private int _lastRegisterAttemptTick;
    private int _lastRegisterLogTick;
    private string _tooltip = "BoxProxy Smart";
    private string _baseTooltip = "BoxProxy Smart";
    private string _speedText = "";
    private bool _proxyOn;
    public Func<List<string>> QuickSwitchOptionsProvider { get; set; }
    public Func<string> CurrentQuickSelectionProvider { get; set; }
    public event Action LatencyTestRequested;
    public event Action<string> QuickSwitchRequested;

    public bool IsRegistered => _registered;
    public bool EnsureRegistered() { if (!_registered) Register(); return _registered; }
    public event Action ShowRequested;
    public event Action ToggleProxyRequested;
    public event Action RestartRequested;
    public event Action ExitRequested;

    public TrayManager()
    {
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
        // 注意：不能使用 HWND_MESSAGE 仅消息窗口，Windows 11 的 Shell_NotifyIcon 会返回 ERROR_ACCESS_DENIED(5)。
        // 使用 0×0 的隐藏顶层窗口（WinForms NotifyIcon 内部也是顶层窗口）。
        var p = new HwndSourceParameters("BoxProxyPC_TrayHostWindow")
        {
            Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = 0, ParentWindow = IntPtr.Zero
        };
        _source = new HwndSource(p);
        _hwnd = _source.Handle;
        _source.AddHook(WndProc);

        if (File.Exists(AppPaths.AppIcon))
        {
            _hIcon = LoadImage(IntPtr.Zero, AppPaths.AppIcon, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
            if (_hIcon != IntPtr.Zero) _ownsIcon = true;
        }
        if (_hIcon == IntPtr.Zero) _hIcon = LoadIcon(IntPtr.Zero, IDI_APPLICATION);
        Register();
    }

    private NOTIFYICONDATAW BaseData()
    {
        return new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = _uID,
            szTip = Truncate(_tooltip, 120),
            szInfo = "",
            szInfoTitle = "",
            hIcon = IntPtr.Zero
        };
    }

    private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) ? "BoxProxy Smart" : (s.Length > max ? s.Substring(0, max) : s);

    private void Register()
    {
        if (_registered || _disposed) return;
        int now = Environment.TickCount;
        if (now - _lastRegisterAttemptTick < 4000 && _lastRegisterAttemptTick != 0) return;
        _lastRegisterAttemptTick = now;
        try
        {
            var data = BaseData();
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            data.uCallbackMessage = WM_TRAY;
            data.hIcon = _hIcon;
            bool ok = Shell_NotifyIconW(NIM_ADD, ref data);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            _registered = ok;
            if (ok)
            {
                // 版本 4 回调：lParam 低字为通知码，高字为图标 id
                var v = BaseData();
                v.uFlags = 0;
                v.uVersion = 4;
                Shell_NotifyIconW(NIM_SETVERSION, ref v);
                AppLog.Write($"原生托盘图标注册成功: Shell_NotifyIconW(NIM_ADD)=true, hWnd=0x{_hwnd.ToInt64():X}, icon={(File.Exists(AppPaths.AppIcon) ? "assets/app.ico (蓝色 B)" : "默认图标")}");
            }
            else if (now - _lastRegisterLogTick > 10000)
            {
                _lastRegisterLogTick = now;
                AppLog.Write($"原生托盘图标注册失败: Shell_NotifyIconW(NIM_ADD)=false, Win32 错误={err}, hWnd=0x{_hwnd.ToInt64():X}");
            }
        }
        catch (Exception ex) { AppLog.Write("原生托盘注册异常: " + ex.Message); }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreatedMsg && _taskbarCreatedMsg != 0)
        {
            AppLog.Write("检测到资源管理器 TaskbarCreated，重新注册托盘图标");
            _registered = false;
            Register();
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WM_TRAY)
        {
            long lp = lParam.ToInt64();
            int code = (int)(lp & 0xFFFF);
            if (code == WM_LBUTTONUP || code == WM_LBUTTONDBLCLK || code == NIN_SELECT || code == NIN_KEYSELECT)
            {
                ShowRequested?.Invoke();
            }
            else if (code == WM_RBUTTONUP || code == WM_CONTEXTMENU)
            {
                ShowContextMenu();
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        try
        {
            GetCursorPos(out POINT pt);
            IntPtr menu = CreatePopupMenu();
            AppendMenuW(menu, MF_STRING, new IntPtr(100), "显示主界面");
            AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new IntPtr(101), _proxyOn ? "系统代理：已开启" : "系统代理：已关闭");
            AppendMenuW(menu, MF_STRING, new IntPtr(104), "测速：智能选择组");
            List<string> opts = null;
            try { opts = QuickSwitchOptionsProvider?.Invoke() ?? new List<string>(); string cur = CurrentQuickSelectionProvider?.Invoke() ?? ""; if (opts.Count > 0) { IntPtr sub = CreatePopupMenu(); for (int i = 0; i < opts.Count; i++) AppendMenuW(sub, MF_STRING | (opts[i] == cur ? MF_CHECKED : 0), new IntPtr(1000 + i), opts[i]); AppendMenuW(menu, MF_POPUP, sub, "快速切换策略组"); } else opts = new List<string>(); } catch { opts = new List<string>(); }
            AppendMenuW(menu, MF_STRING, new IntPtr(102), "重启内核");
            AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new IntPtr(103), "退出 BoxProxy Smart");
            SetMenuDefaultItem(menu, 100, 0);
            SetForegroundWindow(_hwnd);
            int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            DestroyMenu(menu);
            PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (cmd == 100) ShowRequested?.Invoke();
            else if (cmd == 101) ToggleProxyRequested?.Invoke();
            else if (cmd == 102) RestartRequested?.Invoke();
            else if (cmd == 103) ExitRequested?.Invoke();
            else if (cmd == 104) LatencyTestRequested?.Invoke();
            else if (cmd >= 1000 && opts != null && cmd - 1000 < opts.Count) QuickSwitchRequested?.Invoke(opts[cmd - 1000]);
        }
        catch (Exception ex) { AppLog.Write("托盘右键菜单异常: " + ex.Message); }
    }

    public void UpdateStatus(string tooltip, bool running, bool proxyOn, string speedText = null)
    {
        if (_disposed) return;
        _proxyOn = proxyOn;
        _baseTooltip = string.IsNullOrEmpty(tooltip) ? "BoxProxy Smart" : tooltip;
        _speedText = running ? (speedText ?? "") : "";
        string t = string.IsNullOrEmpty(_speedText) ? _baseTooltip : $"{_baseTooltip} · {_speedText}";
        t = Truncate(t, 120);
        bool changed = t != _tooltip;
        _tooltip = t;
        if (!_registered) Register();
        if (!_registered || !changed) return;
        try
        {
            var data = BaseData();
            data.uFlags = NIF_TIP;
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
        catch { }
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed) return;
        if (!_registered) Register();
        if (!_registered) { AppLog.Write("托盘气泡未显示：图标未注册"); return; }
        try
        {
            var data = BaseData();
            data.uFlags = NIF_INFO;
            data.szInfoTitle = (title ?? "BoxProxy Smart").Length > 60 ? title.Substring(0, 60) : (title ?? "BoxProxy Smart");
            data.szInfo = (text ?? "").Length > 250 ? text.Substring(0, 250) : (text ?? "");
            data.dwInfoFlags = NIIF_INFO;
            data.uVersion = 5000; // NIF_INFO 时该字段复用为显示时长(ms)
            bool ok = Shell_NotifyIconW(NIM_MODIFY, ref data);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            AppLog.Write(ok ? $"托盘气泡已提交: {data.szInfoTitle} - {data.szInfo}" : $"托盘气泡提交失败: Win32 错误={err}");
        }
        catch (Exception ex) { AppLog.Write("托盘气泡异常: " + ex.Message); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_registered)
            {
                var data = BaseData();
                data.uFlags = 0;
                Shell_NotifyIconW(NIM_DELETE, ref data);
                _registered = false;
            }
        }
        catch { }
        try { _source.RemoveHook(WndProc); _source.Dispose(); } catch { }
        try { if (_ownsIcon && _hIcon != IntPtr.Zero) DestroyIcon(_hIcon); } catch { }
    }
}
