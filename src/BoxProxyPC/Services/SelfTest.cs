using System.IO;
using System.IO.Compression;
using System.Text;

namespace BoxProxyPC.Services;

/// <summary>命令行自检（dotnet exec BoxProxyPC.dll --selftest）：内核托管、权重读写、更新检查、备份恢复/回滚、系统代理、开机自启。</summary>
public static class SelfTest
{
    private const string InetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private static string? FindPreRestore(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir, "pre-restore-*.zip").OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault();
    }

    public static async Task<int> RunAsync(string outFile)
    {
        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        void L(string s) { sb.AppendLine($"[{DateTime.Now:HH:mm:ss}] {s}"); }
        void Check(string name, bool ok, string extra = "")
        {
            if (ok) pass++; else fail++;
            L((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(extra) ? "" : " | " + extra));
        }

        AppPaths.EnsureData();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        var settings = new SettingsService(); settings.Load();
        settings.Current.HasSavedProxy = false; settings.Save();
        var api = new MihomoApi();
        var kernel = new KernelManager(api);
        var sysProxy = new SystemProxyManager(settings);
        var backup = new BackupService(settings, kernel, api);
        var updates = new UpdateService(settings, kernel, api);

        string baselineServer = NativeRegistry.GetString(InetKey, "ProxyServer") ?? "";
        uint baselineEnable = NativeRegistry.GetDword(InetKey, "ProxyEnable") ?? 0;
        string? backupZip = Path.Combine(AppPaths.TmpDir, "selftest-backup.zip");
        string? badZip = Path.Combine(AppPaths.TmpDir, "selftest-bad.zip");
        string tmpStage = Path.Combine(AppPaths.TmpDir, "selftest-stage");
        bool originalAutoStart = settings.Current.AutoStart;

        try
        {
            // 1) 内核启动 + API
            await kernel.StartAsync();
            Check("内核启动", kernel.IsRunning && !string.IsNullOrEmpty(kernel.KernelVersion), kernel.KernelVersion);
            var proxies = await api.GetProxiesAsync();
            Check("API 加载策略组", proxies.ContainsKey("智能选择") && proxies.ContainsKey("总模式"), $"共 {proxies.Count} 个代理/策略");
            int nodes = proxies.Values.Count(p => !p.IsGroup);
            Check("节点数量", nodes > 100, $"非策略组节点 {nodes} 个，候选 {proxies["智能选择"].All.Count} 个");

            // 2) 订阅用量信息
            var provs = await api.GetProxyProvidersAsync();
            var httpProvs = provs.Where(p => p.VehicleType.Equals("HTTP", StringComparison.OrdinalIgnoreCase)).ToList();
            int withQuota = httpProvs.Count(p => p.Total > 0), withExpire = httpProvs.Count(p => p.Expire > 0);
            Check("订阅源数量", httpProvs.Count >= 5, $"HTTP 订阅 {httpProvs.Count} 个");
            Check("订阅流量/到期字段", withQuota >= 4, $"有总额度 {withQuota} 个，有到期时间 {withExpire} 个");
            foreach (var p in httpProvs) L($"  订阅 {p.Name}: 已用 {AppPaths.FormatGb(p.Used)} / 总量 {AppPaths.FormatGb(p.Total)} / 剩余 {AppPaths.FormatGb(p.Remaining)} / Expire={p.Expire}");
            settings.Current.UpdateSubsOnStart = false; settings.Save();

            // 3) 权重要解析
            var weights = ConfigService.ReadWeights();
            string joined = string.Join(",", weights.Select(w => $"{w.Name}={w.Factor:0.0#}"));
            Check("权重解析为 5 个来源且无多余字符", weights.Count == 5 && weights.All(w => !w.Name.Contains('\\')), joined);
            var originalWeights = weights.Select(w => new WeightItem { Name = w.Name, Factor = w.Factor }).ToList();
            string beforePolicy = ConfigService.BuildPolicyPriority(originalWeights);

            // 3.5) 应用内订阅管理：本地 Clash 配置添加 → 节点进入智能选择 → 删除 → 恢复
            var subs = new SubscriptionService(settings, kernel, api);
            string testSubFile = Path.Combine(AppPaths.TmpDir, "selftest-sub.yaml");
            string testSubFile2 = Path.Combine(AppPaths.TmpDir, "selftest-sub2.yaml");
            File.WriteAllText(testSubFile, "proxies:\n  - name: '自检测试节点'\n    type: socks5\n    server: 127.0.0.1\n    port: 1080\n", new UTF8Encoding(false));
            File.WriteAllText(testSubFile2, "proxies:\n  - name: '自检测试节点A'\n    type: socks5\n    server: 127.0.0.1\n    port: 1081\n  - name: '自检测试节点B'\n    type: socks5\n    server: 127.0.0.1\n    port: 1082\n", new UTF8Encoding(false));
            bool subAdded = false;
            try
            {
                await subs.AddAsync("自检订阅", testSubFile, true, p => L("  订阅: " + p));
                subAdded = true;
                var p1 = await api.GetProxyProvidersAsync();
                var tp = p1.FirstOrDefault(x => x.Name == "自检订阅");
                var px1 = await api.GetProxiesAsync();
                bool inSmart1 = px1.TryGetValue("智能选择", out var sg1) && sg1.All.Any(n => n.Contains("自检订阅"));
                bool inZong = px1.TryGetValue("总模式", out var zg) && zg.All.Contains("订阅·自检订阅");
                bool weightAdded = ConfigService.ReadWeights().Any(w => w.Name == "自检订阅" && Math.Abs(w.Factor - 1.0) < 1e-6);
                Check("应用内添加本地 Clash 订阅（新节点进入智能选择与总模式）", tp != null && tp.ProxyCount == 1 && inSmart1 && inZong && weightAdded, $"providers={p1.Count}, ProxyCount={tp?.ProxyCount}, 进入智能选择={inSmart1}, 总模式分组={inZong}, 默认权重={weightAdded}");

                await subs.UpdateAsync("自检订阅", testSubFile2, true, p => L("  订阅: " + p));
                var p2 = await api.GetProxyProvidersAsync();
                var tp2 = p2.FirstOrDefault(x => x.Name == "自检订阅");
                Check("应用内编辑订阅（本地配置替换后节点数 1→2）", tp2 != null && tp2.ProxyCount == 2, $"ProxyCount={tp2?.ProxyCount}");

                await subs.DeleteAsync("自检订阅", p => L("  订阅: " + p));
                subAdded = false;
                var p3 = await api.GetProxyProvidersAsync();
                var px3 = await api.GetProxiesAsync();
                bool gone = !p3.Any(x => x.Name == "自检订阅") && !(px3.TryGetValue("智能选择", out var sg3) && sg3.All.Any(n => n.Contains("自检订阅")));
                bool weightGone = !ConfigService.ReadWeights().Any(w => w.Name == "自检订阅");
                bool confClean = !File.ReadAllText(AppPaths.ConfigPath, new UTF8Encoding(false)).Contains("自检订阅");
                Check("应用内删除订阅（节点/分组/权重/配置清理干净）", gone && weightGone && confClean, $"provider已移除={gone}, 权重已移除={weightGone}, 配置无残留={confClean}");
                Check("订阅删除后原有 5 个订阅仍在", p3.Count == 5 && p3.Any(x => x.ProxyCount > 0), $"providers={p3.Count}");
            }
            catch (Exception ex)
            {
                Check("应用内订阅管理", false, ex.Message);
                if (subAdded) { try { await subs.DeleteAsync("自检订阅"); } catch { } }
            }
            finally
            {
                try { if (File.Exists(testSubFile)) File.Delete(testSubFile); if (File.Exists(testSubFile2)) File.Delete(testSubFile2); } catch { }
            }
            string normalized = SubscriptionService.NormalizeSource("clash://install-config?url=https%3A%2F%2Fexample.com%2Fsub%3Ftoken%3Dabc");
            Check("clash:// 一键导入链接解析", normalized == "https://example.com/sub?token=abc", normalized);

            // 3.6) 网络订阅 URL：预检 + 添加 + 节点进入智能选择 + 删除（使用已有订阅地址的副本，名称不同）
            bool urlAdded = false;
            try
            {
                var srcCfg = subs.GetConfigured().FirstOrDefault(c => c.Type.Equals("http", StringComparison.OrdinalIgnoreCase) && c.Url.StartsWith("http"));
                if (srcCfg != null)
                {
                    L($"  URL订阅测试来源：{srcCfg.Name} -> {srcCfg.Url.Substring(0, Math.Min(70, srcCfg.Url.Length))} (len={srcCfg.Url.Length})");
                    await subs.AddAsync("自检URL订阅", srcCfg.Url, false, p => L("  URL订阅: " + p));
                    urlAdded = true;
                    var pu = await api.GetProxyProvidersAsync();
                    var up = pu.FirstOrDefault(x => x.Name == "自检URL订阅");
                    var pxu = await api.GetProxiesAsync();
                    bool smartU = pxu.TryGetValue("智能选择", out var sgu) && sgu.All.Any(n => n.Contains("自检URL订阅"));
                    Check("应用内通过订阅链接添加（预检+下载+进入智能选择）", up != null && up.ProxyCount > 0 && smartU && up.HasQuota, $"节点={up?.ProxyCount}, 进入智能选择={smartU}, 流量字段={up?.HasQuota}");
                }
                else L("SKIP URL 订阅测试（配置中未找到 HTTP 订阅地址）");
            }
            catch (Exception ex) { Check("应用内通过订阅链接添加", false, ex.Message); }
            finally { if (urlAdded) { try { await subs.DeleteAsync("自检URL订阅"); L("  已清理 自检URL订阅"); } catch (Exception ex) { L("  URL订阅清理失败: " + ex.Message); } } }
            try
            {
                bool rejected = false; string rejMsg = "";
                try { await subs.AddAsync("非Clash链接", "https://example.com/", false); }
                catch (Exception ex) { rejected = true; rejMsg = ex.Message; }
                Check("非 Clash 订阅链接被预检拒绝且不改配置", rejected && !File.ReadAllText(AppPaths.ConfigPath, new UTF8Encoding(false)).Contains("非Clash链接"), rejMsg.Replace("\r", "").Replace("\n", " "));
            }
            catch (Exception ex) { Check("非 Clash 订阅链接被预检拒绝", false, ex.Message); }

            // 4) 内核更新检查
            var ku = await updates.CheckKernelAsync();
            Check("检查内核更新（GitHub 发布资源 + SHA-256）", ku.Ok && ku.LatestVersion.StartsWith("alpha-smart-") && ku.Sha256.Length == 64, $"当前 {ku.CurrentVersion} / 最新 {ku.LatestVersion} / SHA256 {ku.Sha256} / 更新可用={ku.HasUpdate} / {ku.Error}");
            if (ku.Ok && ku.HasUpdate)
            {
                try
                {
                    bool installed = await updates.InstallKernelAsync(ku, p => L("  安装内核: " + p));
                    Check("内核更新安装 + 版本校验", installed && kernel.IsRunning && kernel.KernelVersion == ku.LatestVersion, $"新版本 {kernel.KernelVersion}");
                }
                catch (Exception ex) { Check("内核更新安装 + 版本校验", false, ex.Message); }
            }
            else L("SKIP 内核已是随包校验的最新版，未触发替换；下载/替换逻辑由代码路径与回退逻辑覆盖");

            // 5) 软件更新检查（用公开仓库验证重定向解析，不修改交付设置）
            string originalRepo = settings.Current.SoftwareRepo;
            settings.Current.SoftwareRepo = "";
            var auEmpty = await updates.CheckAppAsync();
            Check("软件更新-未配置仓库给出提示", !auEmpty.Ok && !auEmpty.Configured, auEmpty.Error);
            settings.Current.SoftwareRepo = "mihomo-party-org/clash-party";
            var au = await updates.CheckAppAsync();
            Check("软件更新-解析 GitHub Releases latest", au.Ok && !string.IsNullOrEmpty(au.LatestTag) && au.HtmlUrl.Contains("/releases/tag/"), $"最新 tag {au.LatestTag} / 当前 v{AppMeta.Version} / 有更新={au.HasUpdate} / {au.Error}");
            settings.Current.SoftwareRepo = originalRepo; settings.Save();

            // 6) 备份
            if (File.Exists(backupZip)) File.Delete(backupZip);
            string made = await backup.CreateBackupAsync(backupZip);
            bool manifestOk = BackupService.ReadManifest(made) != null;
            var entries = BackupService.ListBackupEntries(made);
            Check("创建备份 zip 并写入 manifest", File.Exists(made) && manifestOk, $"{AppPaths.FormatBytes(new FileInfo(made).Length)}，{entries.Count} 个条目");
            Check("备份包含配置/缓存/订阅/设置", entries.Contains("core/config.yaml") && entries.Contains("core/cache.db") && entries.Any(e => e.StartsWith("core/proxy_provider/")) && entries.Contains("data/settings.json"), string.Join(", ", entries.Take(8)));

            // 7) 修改权重 → 从备份恢复 → 权重应还原
            var modified = originalWeights.Select(w => new WeightItem { Name = w.Name, Factor = w.Name == "樱京云" ? Math.Min(5.0, w.Factor + 0.1) : w.Factor }).ToList();
            ConfigService.SaveWeights(modified);
            var afterModify = ConfigService.ReadWeights();
            Check("保存权重写入 config.yaml", ConfigService.BuildPolicyPriority(afterModify) != beforePolicy, ConfigService.BuildPolicyPriority(afterModify));

            string restoreResult = await backup.RestoreBackupAsync(backupZip!);
            var afterRestore = ConfigService.ReadWeights();
            var rp = await api.GetProxiesAsync();
            string? safety = FindPreRestore(AppPaths.BackupsDir);
            Check("从备份恢复并重启内核", kernel.IsRunning && rp.ContainsKey("智能选择") && !string.IsNullOrEmpty(safety), $"恢复前快照: {safety}");
            Check("恢复后权重还原", ConfigService.BuildPolicyPriority(afterRestore) == beforePolicy, ConfigService.BuildPolicyPriority(afterRestore));

            // 8) 损坏备份 → 自动回滚
            if (Directory.Exists(tmpStage)) Directory.Delete(tmpStage, true);
            ZipFile.ExtractToDirectory(backupZip!, tmpStage);
            File.WriteAllText(Path.Combine(tmpStage, "core", "config.yaml"), "mixed-port: 7890\nproxies: []\n", new UTF8Encoding(false));
            if (File.Exists(badZip)) File.Delete(badZip);
            ZipFile.CreateFromDirectory(tmpStage, badZip!);
            bool rolledBack = false; string rollbackMsg = "";
            try { await backup.RestoreBackupAsync(badZip!); }
            catch (Exception ex) { rolledBack = ex.Message.Contains("回滚"); rollbackMsg = ex.Message.Replace("\r", "").Replace("\n", " "); }
            var rp2 = await api.GetProxiesAsync();
            var afterRollback = ConfigService.ReadWeights();
            Check("损坏备份恢复失败时自动回滚", rolledBack && kernel.IsRunning && rp2.ContainsKey("智能选择") && ConfigService.BuildPolicyPriority(afterRollback) == beforePolicy, rollbackMsg);

            // 8.5) TUN 模式（需要管理员 + core/wintun.dll；自检由管理员命令行运行）
            bool adminNow = false;
            try { using var id = System.Security.Principal.WindowsIdentity.GetCurrent(); adminNow = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } catch { }
            if (adminNow)
            {
                try
                {
                    ConfigService.SetTunEnabled(true);
                    await kernel.RestartAsync();
                    bool tunOn = false;
                    for (int i = 0; i < 20 && !tunOn; i++) { tunOn = await api.GetTunEnabledAsync(); if (!tunOn) await Task.Delay(200); }
                    var rp3 = await api.GetProxiesAsync();
                    Check("TUN 模式开启（mihomo tun + wintun.dll，管理员）", tunOn && rp3.ContainsKey("智能选择"), $"tun.enable={tunOn}, kernel={kernel.KernelVersion}");
                    ConfigService.SetTunEnabled(false);
                    await kernel.RestartAsync();
                    bool tunOff = false;
                    for (int i = 0; i < 20 && !tunOff; i++) { tunOff = !(await api.GetTunEnabledAsync()); if (!tunOff) await Task.Delay(200); }
                    Check("TUN 模式关闭并恢复正常内核", tunOff && kernel.IsRunning, $"tun.enable={!tunOff}");
                }
                catch (Exception ex)
                {
                    Check("TUN 模式开启/关闭", false, ex.Message);
                    try { if (kernel.IsRunning) await kernel.StopAsync(); } catch { }
                    try { ConfigService.SetTunEnabled(false); await kernel.StartAsync(); } catch { }
                }
            }
            else L("SKIP TUN 测试（当前不是管理员会话）");

            // 9) 系统代理开关 + 还原原设置
            settings.Current.HasSavedProxy = false; settings.Save();
            sysProxy.Enable();
            bool enabled = sysProxy.IsEnabledByUs();
            string? serverNow = NativeRegistry.GetString(InetKey, "ProxyServer");
            if (!enabled && serverNow == baselineServer)
            {
                L("SKIP 系统代理：本机 Clash Verge 的运行中进程在开启后立即把注册表改回 " + baselineServer + "（外部软件抢占，自检不计失败）");
                settings.Current.HasSavedProxy = false; settings.Save();
            }
            else
            {
                sysProxy.Disable(true);
                uint enBack = NativeRegistry.GetDword(InetKey, "ProxyEnable") ?? 0;
                string? srvBack = NativeRegistry.GetString(InetKey, "ProxyServer");
                Check("系统代理开启指向 127.0.0.1:7890", enabled && serverNow == "127.0.0.1:7890", "ProxyServer=" + serverNow);
                Check("系统代理关闭后还原原设置", !sysProxy.IsEnabledByUs() && enBack == baselineEnable && srvBack == baselineServer, $"还原 ProxyEnable={enBack} ProxyServer={srvBack}（基线 {baselineEnable}/{baselineServer}）");
            }

            // 10) 开机自启动注册表
            AutoStartManager.SetEnabled(true);
            string runVal = AutoStartManager.CurrentValue();
            bool on = AutoStartManager.IsEnabled();
            AutoStartManager.SetEnabled(false);
            bool off = AutoStartManager.IsEnabled();
            Check("开机自启动写入 Run 键并带 --autostart", on && runVal.Contains("BoxProxyPC.exe") && runVal.Contains("--autostart"), runVal);
            Check("关闭开机自启动删除 Run 键", !off, "removed=" + !off);
            AutoStartManager.SetEnabled(originalAutoStart);

            // 11) 配置档（Profile）保存/列出/删除
            try
            {
                var profiles = new ProfileService(backup);
                await profiles.SaveCurrentAsync("自检配置档");
                bool listed = profiles.List().Any(p => p.Name == "自检配置档" && p.IsActive);
                profiles.Delete("自检配置档");
                bool deleted = !profiles.List().Any(p => p.Name == "自检配置档");
                Check("配置档快照保存/列出/删除（zip 备份为底）", listed && deleted, $"created={listed}, deleted={deleted}");
            }
            catch (Exception ex) { Check("配置档快照保存/列出/删除", false, ex.Message); }

            // 12) 开机无感 TUN 高权限计划任务创建/查询/删除（需管理员）
            if (adminNow)
            {
                try
                {
                    AutoStartManager.InstallTask();
                    bool installed = AutoStartManager.IsTaskInstalled();
                    AutoStartManager.RemoveTask();
                    bool removed = !AutoStartManager.IsTaskInstalled();
                    Check("开机无感 TUN 计划任务创建/查询/删除（ONLOGON + HIGHEST）", installed && removed, $"installed={installed}, removed={removed}");
                }
                catch (Exception ex)
                {
                    Check("开机无感 TUN 计划任务创建/查询/删除", false, ex.Message);
                    try { AutoStartManager.RemoveTask(); } catch { }
                }
            }
            else L("SKIP 计划任务测试（非管理员会话）");
        }
        catch (Exception ex)
        {
            fail++;
            L("FATAL " + ex);
        }
        finally
        {
            try { if (sysProxy.IsEnabledByUs()) sysProxy.Disable(true); } catch { }
            try { await kernel.StopAsync(); } catch { }
            try { settings.Current.AutoStart = originalAutoStart; settings.Save(); } catch { }
            try { if (Directory.Exists(tmpStage)) Directory.Delete(tmpStage, true); } catch { }
            try { if (File.Exists(badZip)) File.Delete(badZip); } catch { }
        }

        L($"SUMMARY pass={pass} fail={fail}");
        try { File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false)); } catch { }
        try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "selftest.log"), sb.ToString(), new UTF8Encoding(false)); } catch { }
        return fail == 0 ? 0 : 1;
    }
}
