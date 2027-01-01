using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BoxProxyPC.Services;

/// <summary>直接调用 advapi32 读写 HKCU（.NET 10 的 RegistryKey.OpenSubKey(writable) 在本机 Internet Settings 键上会被拒绝，Win32 API 正常）。</summary>
public static class NativeRegistry
{
    private static readonly IntPtr HKCU = new(unchecked((int)0x80000001));
    private const int KEY_QUERY_VALUE = 0x0001;
    private const int KEY_SET_VALUE = 0x0002;
    private const int KEY_READ = 0x20019;
    private const int REG_SZ = 1;
    private const int REG_DWORD = 4;
    private const int ERROR_FILE_NOT_FOUND = 2;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegOpenKeyEx(IntPtr hKey, string lpSubKey, int ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueEx(IntPtr hKey, string lpValueName, IntPtr lpReserved, out int lpType, byte[] lpData, ref int lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegSetValueEx(IntPtr hKey, string lpValueName, int reserved, int dwType, byte[] lpData, int cbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteValue(IntPtr hKey, string lpValueName);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);

    private static Exception Err(int code, string what) => new Win32Exception(code, $"{what}失败（Win32 错误 {code}）");

    private static IntPtr Open(string subKey, int access)
    {
        int rc = RegOpenKeyEx(HKCU, subKey, 0, access, out IntPtr h);
        if (rc != 0) throw Err(rc, "打开注册表键 " + subKey);
        return h;
    }

    public static uint? GetDword(string subKey, string name)
    {
        int rc = RegOpenKeyEx(HKCU, subKey, 0, KEY_READ, out IntPtr h);
        if (rc == ERROR_FILE_NOT_FOUND) return null;
        if (rc != 0) throw Err(rc, "打开注册表键 " + subKey);
        try
        {
            int type; byte[] buf = new byte[4]; int size = buf.Length;
            rc = RegQueryValueEx(h, name, IntPtr.Zero, out type, buf, ref size);
            if (rc == ERROR_FILE_NOT_FOUND) return null;
            if (rc != 0) throw Err(rc, "读取注册表值 " + name);
            if (type != REG_DWORD || size < 4) return null;
            return BitConverter.ToUInt32(buf, 0);
        }
        finally { RegCloseKey(h); }
    }

    public static string GetString(string subKey, string name)
    {
        int rc = RegOpenKeyEx(HKCU, subKey, 0, KEY_READ, out IntPtr h);
        if (rc == ERROR_FILE_NOT_FOUND) return null;
        if (rc != 0) throw Err(rc, "打开注册表键 " + subKey);
        try
        {
            int type; byte[] buf = new byte[8192]; int size = buf.Length;
            rc = RegQueryValueEx(h, name, IntPtr.Zero, out type, buf, ref size);
            if (rc == ERROR_FILE_NOT_FOUND) return null;
            if (rc != 0) throw Err(rc, "读取注册表值 " + name);
            if (type != REG_SZ || size <= 0) return null;
            string s = Encoding.Unicode.GetString(buf, 0, Math.Min(size, buf.Length));
            int z = s.IndexOf('\0');
            return z >= 0 ? s.Substring(0, z) : s;
        }
        finally { RegCloseKey(h); }
    }

    public static void SetDword(string subKey, string name, uint value)
    {
        IntPtr h = Open(subKey, KEY_SET_VALUE);
        try
        {
            byte[] data = BitConverter.GetBytes(value);
            int rc = RegSetValueEx(h, name, 0, REG_DWORD, data, data.Length);
            if (rc != 0) throw Err(rc, "写入注册表值 " + name);
        }
        finally { RegCloseKey(h); }
    }

    public static void SetString(string subKey, string name, string value)
    {
        IntPtr h = Open(subKey, KEY_SET_VALUE);
        try
        {
            byte[] data = Encoding.Unicode.GetBytes(value + "\0");
            int rc = RegSetValueEx(h, name, 0, REG_SZ, data, data.Length);
            if (rc != 0) throw Err(rc, "写入注册表值 " + name);
        }
        finally { RegCloseKey(h); }
    }

    public static void DeleteValue(string subKey, string name)
    {
        int rc = RegOpenKeyEx(HKCU, subKey, 0, KEY_SET_VALUE, out IntPtr h);
        if (rc == ERROR_FILE_NOT_FOUND) return;
        if (rc != 0) throw Err(rc, "打开注册表键 " + subKey);
        try
        {
            rc = RegDeleteValue(h, name);
            if (rc != 0 && rc != ERROR_FILE_NOT_FOUND) throw Err(rc, "删除注册表值 " + name);
        }
        finally { RegCloseKey(h); }
    }
}
