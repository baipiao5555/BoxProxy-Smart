using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace BoxProxyPCLauncher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string dll = Path.Combine(baseDir, "BoxProxyPC.dll");
            if (!File.Exists(dll)) { MessageBox.Show("找不到 BoxProxyPC.dll，请保持整个文件夹完整。", "BoxProxy Smart"); return 2; }
            string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (string.IsNullOrEmpty(dotnet) || !File.Exists(dotnet))
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string cand = Path.Combine(pf, "dotnet", "dotnet.exe");
                if (File.Exists(cand)) dotnet = cand; else dotnet = "dotnet";
            }
            string argLine = "exec \"" + dll + "\"";
            foreach (string a in args) argLine += " " + Quote(a);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = dotnet,
                    Arguments = argLine,
                    WorkingDirectory = baseDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动 BoxProxy Smart 失败：\r\n" + ex.Message + "\r\n\r\n需要已安装 .NET 10 Desktop Runtime（Windows x64）。", "BoxProxy Smart");
                return 1;
            }
        }

        private static string Quote(string a)
        {
            if (a.Length == 0) return "\"\"";
            if (a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            return "\"" + a.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
