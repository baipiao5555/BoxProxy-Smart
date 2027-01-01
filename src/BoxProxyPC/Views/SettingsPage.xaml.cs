using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BoxProxyPC.Services;
using Microsoft.Win32;

namespace BoxProxyPC.Views;

public partial class SettingsPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private bool _sync;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) { SyncSwitches(); _ = RefreshAsync(); } };
    }

    public void SyncSwitches()
    {
        if (_sync) return;
        _sync = true;
        try
        {
            var s = AppServices.Settings.Current;
            SwAutoStart.IsChecked = AutoStartManager.IsEnabled();
            SwAutoProxy.IsChecked = s.AutoEnableSystemProxy;
            SwAskOnClose.IsChecked = s.AskOnClose;
            SwProxyGuard.IsChecked = s.ProxyGuard;
            SwServiceTask.IsChecked = s.RunAsServiceTask;
            SwCloseTray.IsChecked = s.CloseToTray;
            bool lan = s.AllowLan;
            try { lan = ConfigService.ReadAllowLan(); } catch { }
            SwLan.IsChecked = lan;
            RbLight.IsChecked = s.Theme == "light";
            RbDark.IsChecked = s.Theme == "dark";
            RbSystem.IsChecked = s.Theme == "system";
            if (!TxtTestUrl.IsFocused) TxtTestUrl.Text = s.TestUrl;
            TxtAboutData.Text = AppPaths.DataDir;
            SwAutoKernelCheck.IsChecked = s.AutoCheckKernelUpdate;
            SwAutoKernelInstall.IsChecked = s.AutoDownloadKernelUpdate;
            SwAutoAppCheck.IsChecked = s.AutoCheckAppUpdate;
            SwAutoSubsOnStart.IsChecked = s.UpdateSubsOnStart;
            if (!TxtSoftwareRepo.IsFocused) TxtSoftwareRepo.Text = s.SoftwareRepo;
        }
        finally { _sync = false; }
    }

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        SyncSwitches();
        string ver = AppServices.Kernel.KernelVersion;
        TxtSettingsVersion.Text = "mihomo " + (string.IsNullOrEmpty(ver) ? "alpha-smart-ff00ee3" : ver);
        TxtAboutKernel.Text = "mihomo Smart (vernesong) · " + (string.IsNullOrEmpty(ver) ? "alpha-smart-ff00ee3" : ver);
        UpdateBackupStatus();
        RefreshUpdateUi();
        await Task.CompletedTask;
    }

    public void RefreshUpdateUi()
    {
        var s = AppServices.Settings.Current;
        var uk = AppServices.Updates.LastKernel;
        var ua = AppServices.Updates.LastApp;
        TxtAboutVersion.Text = $"v{AppMeta.Version} · 原生 WPF (.NET 10)";
        string cur = AppServices.Updates.CurrentKernelVersion();
        if (string.IsNullOrEmpty(uk.CheckedAt))
            TxtKernelUpdateStatus.Text = $"当前内核 {cur} · 上次检查：{(string.IsNullOrEmpty(s.LastKernelCheck) ? "从未" : s.LastKernelCheck)}";
        else if (!uk.Ok)
            TxtKernelUpdateStatus.Text = $"当前内核 {cur} · 检查失败：{uk.Error}";
        else if (uk.HasUpdate)
            TxtKernelUpdateStatus.Text = $"当前 {cur} → 发现新版本 {uk.LatestVersion}（vernesong/mihomo Prerelease-Alpha，Windows amd64 兼容包，含 SHA-256）";
        else
            TxtKernelUpdateStatus.Text = $"当前 {cur} · 已是最新内核（检查于 {uk.CheckedAt}）";
        BtnInstallKernelUpdate.IsEnabled = uk.Ok && uk.HasUpdate;

        if (string.IsNullOrWhiteSpace(s.SoftwareRepo))
            TxtAppUpdateStatus.Text = $"当前 v{AppMeta.Version} · 尚未配置 GitHub 仓库：软件发布后在上方填写 owner/repo 即可检查更新。";
        else if (string.IsNullOrEmpty(ua.CheckedAt))
            TxtAppUpdateStatus.Text = $"当前 v{AppMeta.Version} · 上次检查：{(string.IsNullOrEmpty(s.LastAppCheck) ? "从未" : s.LastAppCheck)}";
        else if (!ua.Configured)
            TxtAppUpdateStatus.Text = ua.Error;
        else if (!ua.Ok)
            TxtAppUpdateStatus.Text = $"检查失败：{ua.Error}";
        else if (ua.HasUpdate)
            TxtAppUpdateStatus.Text = $"发现新版本 {ua.LatestTag}（当前 v{AppMeta.Version}）· {ua.HtmlUrl}";
        else
            TxtAppUpdateStatus.Text = $"当前 v{AppMeta.Version} 已是最新（发布 {ua.LatestTag}，检查于 {ua.CheckedAt}）";
        BtnOpenRelease.IsEnabled = ua.Ok && ua.HasUpdate && !string.IsNullOrEmpty(ua.HtmlUrl);
    }

    private void OnAutoKernelCheckClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        AppServices.Settings.Current.AutoCheckKernelUpdate = SwAutoKernelCheck.IsChecked == true;
        AppServices.Settings.Save();
        Host.ShowToast(AppServices.Settings.Current.AutoCheckKernelUpdate ? "已开启：启动时及每 6 小时自动检查 Smart 内核更新" : "已关闭自动检查内核更新（仍可手动检查）", 3000);
    }

    private void OnAutoKernelInstallClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwAutoKernelInstall.IsChecked == true;
        AppServices.Settings.Current.AutoDownloadKernelUpdate = on;
        if (on)
        {
            AppServices.Settings.Current.AutoCheckKernelUpdate = true;
            _sync = true; SwAutoKernelCheck.IsChecked = true; _sync = false;
        }
        AppServices.Settings.Save();
        Host.ShowToast(on ? "已开启自动下载并安装内核更新（SHA-256 校验，失败自动回退）" : "已关闭自动安装内核更新，仅检查与手动更新", 3400);
    }

    private void OnAutoAppCheckClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        AppServices.Settings.Current.AutoCheckAppUpdate = SwAutoAppCheck.IsChecked == true;
        AppServices.Settings.Save();
        Host.ShowToast(AppServices.Settings.Current.AutoCheckAppUpdate ? "已开启自动检查软件更新" : "已关闭自动检查软件更新", 2400);
    }

    private void OnAutoSubsStartClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        AppServices.Settings.Current.UpdateSubsOnStart = SwAutoSubsOnStart.IsChecked == true;
        AppServices.Settings.Save();
        Host.ShowToast(AppServices.Settings.Current.UpdateSubsOnStart ? "已开启：启动后自动刷新全部订阅" : "已关闭：启动时不再自动刷新订阅", 2600);
    }

    private void OnSaveRepoClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        string repo = (TxtSoftwareRepo.Text ?? "").Trim();
        if (repo.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(repo, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
        {
            Host.ShowToast("仓库格式应为 owner/repo，例如 yourname/BoxProxy-PC", 3500);
            return;
        }
        AppServices.Settings.Current.SoftwareRepo = repo;
        AppServices.Settings.Save();
        AppServices.Updates.LastApp = new AppUpdateInfo(); // 清空旧检查结果，等待重新检查
        RefreshUpdateUi();
        Host.ShowToast(repo.Length == 0 ? "已清空软件发布仓库" : "已保存软件发布仓库：" + repo, 3000);
    }

    private async void OnCheckKernelUpdateClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        BtnCheckKernelUpdate.IsEnabled = false; BtnInstallKernelUpdate.IsEnabled = false;
        TxtKernelUpdateStatus.Text = "正在检查 GitHub 上 vernesong/mihomo 的最新 Smart 内核…";
        try
        {
            var info = await AppServices.Updates.CheckKernelAsync();
            RefreshUpdateUi();
            Host.ShowToast(info.Ok ? (info.HasUpdate ? "发现内核更新：" + info.LatestVersion : "当前已是最新内核") : "检查失败：" + info.Error, 4500);
        }
        finally { BtnCheckKernelUpdate.IsEnabled = true; RefreshUpdateUi(); }
    }

    private async void OnInstallKernelUpdateClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        var info = AppServices.Updates.LastKernel;
        if (info == null || !info.Ok || !info.HasUpdate)
        {
            await AppServices.Updates.CheckKernelAsync();
            info = AppServices.Updates.LastKernel;
            RefreshUpdateUi();
            if (info == null || !info.HasUpdate) { Host.ShowToast(info?.Ok == false ? "检查失败：" + info.Error : "当前已是最新内核", 3500); return; }
        }
        string shaShort = info.Sha256.Length >= 16 ? info.Sha256.Substring(0, 16) + "…" : info.Sha256;
        var confirm = MessageBox.Show($"将把 Smart 内核从 {info.CurrentVersion} 更新到 {info.LatestVersion}。\n\n来源：github.com/vernesong/mihomo（Prerelease-Alpha）\n文件：{info.AssetName}\nSHA-256：{shaShort}\n\n更新过程会短暂重启内核，旧版本会备份到 data/kernel-backup；启动校验失败会自动回退。\n\n确定现在更新？", "确认更新内核", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        BtnCheckKernelUpdate.IsEnabled = false; BtnInstallKernelUpdate.IsEnabled = false;
        try
        {
            await AppServices.Updates.InstallKernelAsync(info, msg => Dispatcher.BeginInvoke(new Action(() => TxtKernelUpdateStatus.Text = msg)));
            MessageBox.Show($"Smart 内核已更新到 {info.LatestVersion}，已通过启动校验。", "内核更新成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "内核更新失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { BtnCheckKernelUpdate.IsEnabled = true; RefreshUpdateUi(); await RefreshAsync(); }
    }

    private async void OnCheckAppUpdateClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        BtnCheckAppUpdate.IsEnabled = false;
        TxtAppUpdateStatus.Text = "正在检查 GitHub Releases…";
        try
        {
            var info = await AppServices.Updates.CheckAppAsync();
            RefreshUpdateUi();
            Host.ShowToast(info.Ok ? (info.HasUpdate ? "发现软件新版本：" + info.LatestTag : "当前软件已是最新版本") : info.Error, 4500);
        }
        finally { BtnCheckAppUpdate.IsEnabled = true; RefreshUpdateUi(); }
    }

    private void OnOpenReleaseClick(object sender, RoutedEventArgs e)
    {
        string url = AppServices.Updates.LastApp?.HtmlUrl;
        if (string.IsNullOrEmpty(url)) { Host?.ShowToast("暂无发布页地址，请先检查更新", 3000); return; }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Host?.ShowToast("无法打开发布页：" + ex.Message, 3500); }
    }

    private void UpdateBackupStatus()
    {
        var s = AppServices.Settings.Current;
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(s.LastBackupPath))
        {
            if (File.Exists(s.LastBackupPath))
            {
                var fi = new FileInfo(s.LastBackupPath);
                parts.Add($"最近备份：{s.LastBackupPath}\n备份时间 {fi.LastWriteTime:yyyy-MM-dd HH:mm:ss} · 大小 {AppPaths.FormatBytes(fi.Length)}");
            }
            else parts.Add("最近备份记录：" + s.LastBackupPath + "（文件已不存在）");
        }
        else parts.Add("尚未备份。点击「立即备份…」生成第一份备份。");
        if (!string.IsNullOrEmpty(s.LastRestorePath)) parts.Add("最近恢复来源：" + s.LastRestorePath);
        TxtBackupStatus.Text = string.Join("\n", parts);
    }

    private void OnAutoStartClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwAutoStart.IsChecked == true;
        try
        {
            AutoStartManager.SetEnabled(on);
            AppServices.Settings.Current.AutoStart = on;
            AppServices.Settings.Save();
            Host.ShowToast(on ? "已开启开机自启动：登录后静默进入托盘，不弹窗口" : "已关闭开机自启动", 3200);
        }
        catch (Exception ex)
        {
            AppLog.Write("设置开机自启动失败: " + ex);
            Host.ShowToast("设置开机自启动失败：" + ex.Message, 4500);
            _sync = true; SwAutoStart.IsChecked = AutoStartManager.IsEnabled(); _sync = false;
        }
    }

    private async void OnAutoProxyClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwAutoProxy.IsChecked == true;
        await Host.SetSystemProxyAsync(on, true);
    }

    private async void OnServiceTaskClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwServiceTask.IsChecked == true;
        var s = AppServices.Settings.Current;
        if (!on)
        {
            try { AutoStartManager.RemoveTask(); } catch { }
            s.RunAsServiceTask = false;
            if (s.AutoStart) AutoStartManager.SetEnabled(true);
            AppServices.Settings.Save();
            Host.ShowToast("已关闭开机无感 TUN（高权限计划任务）；开机自启恢复为普通 Run 方式", 3400);
            SyncSwitches();
            return;
        }
        if (!MainWindow.IsAdmin())
        {
            var r = MessageBox.Show(Host, "配置「开机无感 TUN」需要管理员权限创建高权限计划任务。\n\n将保存设置并以管理员身份重新启动客户端完成配置，是否继续？\n（会弹出一次 UAC 确认框）", "开机无感 TUN", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) { s.RunAsServiceTask = true; AppServices.Settings.Save(); await Host.RelaunchElevatedAsync("--install-task"); }
            else SyncSwitches();
            return;
        }
        try
        {
            AutoStartManager.InstallTask();
            s.RunAsServiceTask = true; s.AutoStart = false; AppServices.Settings.Save();
            AutoStartManager.SetEnabled(false);
            Host.ShowToast("已配置开机无感 TUN：登录后高权限静默启动并自动开启 TUN", 4200);
        }
        catch (Exception ex)
        {
            s.RunAsServiceTask = false; AppServices.Settings.Save();
            Host.ShowToast("配置计划任务失败：" + ex.Message, 4800);
            MessageBox.Show(Host, ex.Message, "开机无感 TUN 配置失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        SyncSwitches();
    }

    private void OnAskOnCloseClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwAskOnClose.IsChecked == true;
        AppServices.Settings.Current.AskOnClose = on;
        AppServices.Settings.Save();
        Host.ShowToast(on ? "已开启：点击 × 时弹出「最小化到托盘 / 退出程序 / 取消」选择框" : "已关闭关闭询问：点 × 将按下面的设置直接最小化或退出", 3400);
    }

    private void OnProxyGuardClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwProxyGuard.IsChecked == true;
        AppServices.Settings.Current.ProxyGuard = on;
        AppServices.Settings.Save();
        Host.ShowToast(on ? "已开启系统代理守护：被其他程序改掉时自动恢复为 127.0.0.1:7890" : "已关闭系统代理守护", 3000);
    }

    private void OnCloseTrayClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwCloseTray.IsChecked == true;
        AppServices.Settings.Current.CloseToTray = on;
        AppServices.Settings.Save();
        Host.ShowToast(on ? "关闭窗口时将最小化到托盘" : "关闭窗口时将直接退出并停止内核", 3000);
    }

    private async void OnLanClick(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        bool on = SwLan.IsChecked == true;
        var s = AppServices.Settings.Current;
        s.AllowLan = on;
        AppServices.Settings.Save();
        try
        {
            ConfigService.SetAllowLan(on);
            Host.ShowToast(on ? "已开启局域网共享，正在重启内核…" : "已关闭局域网共享，正在重启内核…", 1800);
            bool ok = await Host.RestartKernelAsync(false);
            if (ok) Host.ShowToast(on ? "局域网共享已开启：7890 监听所有网卡" : "局域网共享已关闭：仅本机可用", 3200);
            else SyncSwitches();
        }
        catch (Exception ex)
        {
            Host.ShowToast("设置局域网共享失败：" + ex.Message, 4500);
            SyncSwitches();
        }
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (_sync || Host == null) return;
        if (sender is RadioButton rb && rb.Tag is string theme)
        {
            AppServices.Settings.Current.Theme = theme;
            AppServices.Settings.Save();
            ThemeManager.Apply(theme);
            Host.ShowToast("主题已切换：" + (theme == "light" ? "浅色" : theme == "dark" ? "深色" : "跟随系统"), 1800);
        }
    }

    private void OnSaveTestUrlClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        string url = (TxtTestUrl.Text ?? "").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            Host.ShowToast("延迟测试地址必须是 http/https 开头的完整 URL", 3500);
            return;
        }
        AppServices.Settings.Current.TestUrl = url;
        AppServices.Settings.Save();
        Host.ShowToast("延迟测试地址已保存");
    }

    private void OnOpenPanelClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("http://127.0.0.1:9090/ui") { UseShellExecute = true }); }
        catch (Exception ex) { Host?.ShowToast("无法打开面板：" + ex.Message); }
    }

    private void OnOpenDataClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Host?.ShowToast("无法打开目录：" + ex.Message); }
    }

    private void OnOpenBackupsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.BackupsDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.BackupsDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Host?.ShowToast("无法打开备份目录：" + ex.Message); }
    }

    private async void OnRestartClick(object sender, RoutedEventArgs e)
    {
        if (Host != null) await Host.RestartKernelAsync(true);
    }

    private async void OnBackupClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        Directory.CreateDirectory(AppPaths.BackupsDir);
        var dlg = new SaveFileDialog
        {
            Title = "备份 BoxProxy Smart 配置",
            Filter = "BoxProxy 备份 (*.zip)|*.zip",
            InitialDirectory = AppPaths.BackupsDir,
            FileName = $"BoxProxy-Backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            OverwritePrompt = true
        };
        if (dlg.ShowDialog() != true) return;
        BtnBackup.IsEnabled = false; BtnRestore.IsEnabled = false;
        try
        {
            TxtBackupStatus.Text = "正在备份（短暂停止内核以保证缓存一致）…";
            string path = await AppServices.Backup.CreateBackupAsync(dlg.FileName);
            UpdateBackupStatus();
            Host.ShowToast("备份完成：" + Path.GetFileName(path), 3500);
        }
        catch (Exception ex)
        {
            AppLog.Write("备份失败: " + ex);
            TxtBackupStatus.Text = "备份失败：" + ex.Message;
            Host.ShowToast("备份失败：" + ex.Message, 5000);
        }
        finally
        {
            BtnBackup.IsEnabled = true; BtnRestore.IsEnabled = true;
            await RefreshAsync();
        }
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        Directory.CreateDirectory(AppPaths.BackupsDir);
        var dlg = new OpenFileDialog
        {
            Title = "选择要恢复的 BoxProxy 备份",
            Filter = "BoxProxy 备份 (*.zip)|*.zip|所有文件 (*.*)|*.*",
            InitialDirectory = AppPaths.BackupsDir,
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;
        if (BackupService.ReadManifest(dlg.FileName) == null)
        {
            MessageBox.Show("所选文件不是有效的 BoxProxy Smart 备份包（manifest 校验失败）。", "无法恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var entries = BackupService.ListBackupEntries(dlg.FileName);
        string preview = string.Join("\n", entries.Take(12)) + (entries.Count > 12 ? $"\n… 共 {entries.Count} 个文件" : "");
        var confirm = MessageBox.Show($"将从以下备份恢复：\n{dlg.FileName}\n\n包含：\n{preview}\n\n恢复过程会短暂停止内核，恢复前自动生成安全快照；恢复后自动启动内核校验，失败自动回滚。\n\n确定继续？", "确认恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        BtnBackup.IsEnabled = false; BtnRestore.IsEnabled = false;
        try
        {
            TxtBackupStatus.Text = "正在校验并恢复备份…（必要时会自动回滚）";
            string result = await AppServices.Backup.RestoreBackupAsync(dlg.FileName);
            await Host.OnAfterRestoreAsync();
            UpdateBackupStatus();
            Host.ShowToast("备份恢复成功，内核校验通过", 4000);
            MessageBox.Show(result, "恢复成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.Write("恢复失败: " + ex);
            TxtBackupStatus.Text = "恢复失败：" + ex.Message;
            Host.ShowToast("恢复失败：" + ex.Message, 5000);
            MessageBox.Show(ex.Message, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Error);
            try { await Host.OnAfterRestoreAsync(); } catch { }
        }
        finally
        {
            BtnBackup.IsEnabled = true; BtnRestore.IsEnabled = true;
            await RefreshAsync();
        }
    }

    public void OnThemeChanged() => SyncSwitches();
    public void ScrollToOffset(double y) => RootScroll.ScrollToVerticalOffset(y);
}
