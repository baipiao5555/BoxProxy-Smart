# BoxProxy Smart

> **🤖 AI 生成声明**：本项目（客户端代码、界面样式、安装脚本、说明文档以及 Release 中的 zip / EXE 发布包）由 **AI 辅助生成**（在 DeepSeek Harness 中由 AI 助手编写、打包与测试）。AI 生成内容可能存在疏漏或缺陷，仅供学习、研究与个人使用，请自行评估安全与合规风险。
>
> **🙏 不喜勿喷**：这是一个个人业余项目，作者不是专业软件团队，功能、稳定性与兼容性有限。如果它不合你的喜好，直接关闭页面即可，不必恶语相向；遇到问题欢迎理性提 Issue。

原生 Windows（WPF + WPF-UI）代理客户端，托管 **mihomo Smart 内核**（vernesong 分支），主打 Smart 权重选路、机场订阅管理、流量/到期查看、TUN 模式、配置档、备份恢复与开机自启。支持浅色 / 深色 Fluent 主题、原生托盘、实时速率与延迟显示。

> 本项目与 Clash Verge / Clash Party / FlClash / mihomo 官方均无隶属关系；不含任何代理节点、机场订阅或推广链接。**公开版发布包里 core/config.yaml 为空模板（仅 DIRECT/本地直连），不含真实节点与 Token**，使用前请在软件「订阅」页添加你自己的 Clash/Mihomo 订阅链接或本地配置文件。

## 界面预览

> 以下为 v1.4.4 真实 WPF 界面截图（浅色 / 深色、智能选择、节点、配置档、规则、设置更新中心与关闭弹框）。截图在公开仓库中仅作界面展示。

<table>
<tr>
<td width="50%"><img src="docs/screenshots/overview-light.png" alt="概览（浅色）"><br><sub>概览 · 浅色（出口策略=总模式，显示策略/路由/节点/延迟/权重）</sub></td>
<td width="50%"><img src="docs/screenshots/overview-dark.png" alt="概览（深色）"><br><sub>概览 · 深色</sub></td>
</tr>
<tr>
<td><img src="docs/screenshots/smart-light.png" alt="智能选择"><br><sub>智能选择：Smart 权重编辑 + 候选节点 + 组测速</sub></td>
<td><img src="docs/screenshots/nodes-light.png" alt="节点与策略组"><br><sub>节点与策略组：测速并排序 / 排序下拉 / ☆ 收藏 / 手动选用</sub></td>
</tr>
<tr>
<td><img src="docs/screenshots/profiles-light.png" alt="配置档"><br><sub>配置档 Profile：多套完整配置快照切换</sub></td>
<td><img src="docs/screenshots/rules-light.png" alt="分流规则"><br><sub>分流规则：106 条规则搜索 / 模式切换</sub></td>
</tr>
<tr>
<td><img src="docs/screenshots/settings-update-light.png" alt="设置与更新"><br><sub>设置：更新中心（内核/软件更新）与备份恢复</sub></td>
<td><img src="docs/screenshots/close-dialog-light.png" alt="关闭弹框（浅色）"><br><sub>关闭弹框 · 浅色（Fluent 卡片选择）</sub></td>
</tr>
<tr>
<td><img src="docs/screenshots/close-dialog-dark.png" alt="关闭弹框（深色）"><br><sub>关闭弹框 · 深色（Mica 居中）</sub></td>
<td></td>
</tr>
</table>

**界面与交互要点**：WPF-UI 4.3 FluentWindow + Fluent 标题栏；浅色 / 深色 / 跟随系统；卡片式布局；长列表虚拟化；原生托盘（蓝色 B 图标、悬停显示实时 ↓/↑ 速率、右键测速与快速切换策略组）；关闭窗口弹出「最小化到托盘 / 退出程序 / 取消」选择框（可记住选择）。

## 下载（Release）

前往 [Releases](https://github.com/baipiao5555/BoxProxy-Smart/releases/latest) 下载 `v1.4.4` 的两个附件：

| 附件 | 说明 |
|---|---|
| `BoxProxy-Smart-Setup-v1.4.4-public.exe` | 标准 EXE 安装向导（NSIS + Modem UI 2，简体中文）：欢迎页 → **自定义安装位置** → 安装 → 完成可立即运行；自动创建桌面/开始菜单快捷方式与卸载项，生成 `Uninstall.exe` |
| `BoxProxy-Smart-PC-v1.4.4-public.zip` | 免安装便携版：解压后直接双击 `BoxProxy-PC\BoxProxyPC.exe` |

系统要求：Windows 10/11 x64、.NET 10 Desktop Runtime (x64)。
首次启动默认开启：开机自启、启动时自动设置系统代理、关闭窗口弹出选择框（最小化到托盘 / 退出程序 / 取消）。以上均可在设置中修改。

> ⚠️ 若本机同时运行 Clash Verge 等会抢系统代理的软件，请先退出它或关闭其系统代理/TUN，否则两边会互相抢占系统代理（客户端自带“系统代理守护”，会恢复 127.0.0.1:7890 并提示）。

## 功能特性

- **概览**：出口策略固定显示「总模式」，旁边显示「策略 · 智能选择」与「路由 · 当前命中的分组」（漏网之鱼 / GitHub / Microsoft / OpenAI / 国外电商 等）；下一行显示实际节点、来源权重、出口延迟与命中规则；右侧质量环显示实时延迟；实时流量曲线与连接概况。
- **智能选择（Smart）**：5 个来源权重编辑（policy-priority，1.50× / 1.00× / 0.50×，步进 0.1）、恢复默认、保存并重启内核、候选节点与测试 Smart 组延迟。
- **节点与策略组**：搜索过滤、排序（默认 / 延迟升 / 降 / 名称 / 收藏优先）、测速并排序（测完自动按延迟升序）、节点 ★ 收藏、手动选用。
- **订阅管理**：应用内 ＋ 添加订阅（Clash http/https 链接、`clash://install-config?url=...`、本地 Clash YAML）；查看节点、编辑、删除、测速、立即更新/全部更新；显示已用 / 剩余 GB / 总流量 / 到期日期与剩余天数（来自机场返回的 subscription-userinfo）。新增订阅自动进入「智能选择」与「总模式 → 订阅·名称」分组，失败自动回滚。
- **代理模式**：系统代理（127.0.0.1:7890，带系统代理守护）；真实 **TUN 模式**（内置 Wintun 0.14.1，管理员权限，非管理员点开关会提示 UAC 重启）；仅手动代理。出站策略：规则 / 全局 / 直连。
- **配置档 Profile**：新建配置档（保存整套 config.yaml + 订阅缓存 + 自定义规则 + 设置）、应用/重新应用、用当前配置覆盖保存、删除；切换前自动安全快照，启动校验失败自动回滚。
- **备份与恢复**：zip 备份 + 恢复前安全快照 + 损坏备份自动回滚。
- **更新**：Smart 内核更新检查（GitHub 发布资源 + checksums.txt SHA-256 校验，可手动/自动检查/自动下载安装，旧内核备份与失败回退）；软件更新检查（填写 GitHub 仓库 owner/repo 后检查 Releases latest，仅提示并打开发布页，不自动安装）。**本公开仓库发布后，设置里填 `baipiao5555/BoxProxy-Smart` 即可检查软件更新**。
- **启动与后台**：开机自启（HKCU Run + `--autostart` 静默无窗口）、关闭窗口选择框（浅色 Fluent 卡片 A / 深色居中 B，可记住选择）、开机无感 TUN（高权限计划任务 `ONLOGON /RL HIGHEST`，`--autostart --tun-on`）、关闭到托盘、允许局域网共享。
- **界面与交互**：WPF-UI 4.3 FluentWindow + Fluent 标题栏；浅色 / 深色 / 跟随系统；Settings 页两列布局避免长文案被开关遮挡；列表虚拟化；空闲 CPU 低；启动优化（内核预启动、首屏并行、页面懒加载，实测约 1.2–2 秒到首屏）。
- **原生托盘**：Shell_NotifyIconW（蓝色 B 图标），悬停显示 `↓/↑` 实时速率；右键菜单：显示主界面 / 系统代理 / 测速：智能选择组 / 快速切换策略组 ▸ / 重启内核 / 退出。
- **其它**：运行日志、活动连接、规则列表与搜索、浅/深色、TUN、备份恢复、导入导出截图等。

## 快速开始

1. 下载并运行 `BoxProxy-Smart-Setup-v1.4.4-public.exe`，选择安装位置（可点「浏览…」改到任意目录，如 `D:\BoxProxy Smart`），安装完成后勾选「立即运行」。
2. 打开左侧「订阅」→「＋ 添加订阅」：粘贴你的 Clash/Mihomo 订阅链接，或选择本地 Clash YAML 配置，点击「添加并加载」。
3. 概览顶部开启「系统代理」，或在有管理员权限时开启「TUN 模式」。
4. 在「智能选择」可调整来源权重；在「节点」可按延迟排序测速、收藏节点；在「配置档」可保存多套配置快照。

## 仓库结构

```
src/BoxProxyPC/        WPF 客户端源码（.NET 10，C# + XAML）
src/Launcher.cs        启动器源码（.NET Framework 4.x WinExe，调用 dotnet exec BoxProxyPC.dll）
installer/             公开版 NSIS 安装脚本 installer_public.nsi 与 stop_running.ps1
config-template/       公开版空模板 config.yaml（无节点/订阅/Token）
docs/screenshots/      界面预览截图（README 中展示）
LICENSE                MIT（本项目源码）
THIRD_PARTY_NOTICES.md 第三方组件与许可
```

## 从源码构建（简述）

需要：.NET 10 SDK（含 WindowsDesktop）、NSIS 3.13、ILSpy 等非必需。

1. 编译客户端：`dotnet publish src/BoxProxyPC/BoxProxyPC.csproj -c Release -o out`，再把 `src/Launcher.cs` 用 .NET Framework `csc.exe` 编译成 `BoxProxyPC.exe` 放到 out（图标 `assets/app.ico`）。
2. 准备 `payload\`：把 out 的 dll/deps/runtimeconfig/Wpf.Ui*.dll/assets 放入；`payload\core\` 放入自行获取的 `mihomo-smart.exe`（vernesong/mihomo Smart 版，本仓库不再分发第三方内核二进制）、`wintun.dll`（wintun 0.14.1）、`Model.bin`、Geo 数据、`webroot/Zash`，并把 `config-template/config.yaml` 复制为 `core/config.yaml`。
3. 便携版：把 payload 打成 zip。安装版：将 `installer/installer_public.nsi` 里的 `public_payload` 改为你的 payload 目录，运行 `makensis installer_public.nsi`（脚本输出文件名可按需改）。
4. 运行前在 `payload\core\config.yaml` 的 `mixed-port: 7890` / `external-controller: 127.0.0.1:9090` 与客户端代码约定保持一致。

> 本仓库源码不包含任何真实订阅链接、节点、Token、缓存或个人数据；Release 公开包中同样已全部移除。

## 使用的组件（详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)）

| 组件 | 版本 / 来源 | 用途 | 许可 |
|---|---|---|---|
| .NET 10 / WPF (WindowsDesktop) | Microsoft | 原生界面框架 | MIT |
| WPF-UI | 4.3.0 · https://github.com/lepoco/wpfui | FluentWindow、TitleBar、主题资源、控件样式 | MIT |
| mihomo Smart | vernesong/mihomo `alpha-smart-ff00ee3` · https://github.com/vernesong/mihomo | 代理内核、Smart 策略组、LightGBM 选路 | GPL-3.0 |
| mihomo 上游 | MetaCubeX/mihomo | 内核基础 | GPL-3.0 |
| Wintun | 0.14.1 · WireGuard LLC | Windows TUN 虚拟网卡 | WireGuard Prebuilt Binaries License（见 `core/wintun-LICENSE.txt`） |
| LightGBM Model.bin | vernesong/mihomo LightGBM-Model | Smart 选路模型 | 随上游发布 |
| GeoIP / GeoSite / ASN 数据 | MetaCubeX/meta-rules-dat、MaxMind GeoLite2 等 | 地理与规则数据 | 上游各自许可 |
| Zashboard (Zash) | https://github.com/Zephyruso/zashboard | 控制面板 Web 静态资源 | MIT |
| NSIS | 3.13 | EXE 安装向导 | zlib/libpng |

> 本项目使用 AI 辅助生成；界面图标与样式为本地设计实现（蓝色 B 图标）。没有使用 Electron / WebView2 / Node / HandyControl / MahApps / ModernWpf。

## 免责声明

- 本软件按“现状”提供，不附带任何明示或暗示担保；作者不对使用本软件造成的任何直接或间接损失负责。
- 仅供学习、研究与个人使用；请遵守你所在地区的法律法规，不要用于任何违法用途；不得用于传播恶意软件、侵犯他人权益或未经授权的网络活动。
- 软件不提供任何代理节点/机场订阅；用户自行添加的订阅来源与本项目无关。
- 软件由 AI 辅助生成，可能存在缺陷或安全风险；生产/敏感环境请自行审计代码后使用。
- **不喜勿喷**：觉得不好用请直接关闭或 Fork 自行修改，理性反馈欢迎 Issue。

## 许可

- 本仓库原创源码：MIT（见 [LICENSE](LICENSE)）。
- 第三方组件：遵循各自许可（见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)）。

## 致谢

感谢 lepoco/wpfui、vernesong、MetaCubeX、WireGuard/Wintun、Zashboard、NSIS 以及所有开源社区作者。
