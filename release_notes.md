# BoxProxy Smart v1.4.4（公开版 · AI 生成 · 不喜勿喷）

> **🤖 AI 生成声明**：本版本客户端代码、界面、安装脚本、文档与发布包由 AI 辅助生成，仅供学习交流；可能存在缺陷，请自行评估风险。
> **🙏 不喜勿喷**：个人业余项目，不喜请直接关闭页面或 Fork；理性反馈欢迎 Issue。

## 附件

| 文件 | 大小 | SHA-256 | 说明 |
|---|---|---|---|
| `BoxProxy-Smart-Setup-v1.4.4-public.exe` | 约 42.1 MB | `a9439405bebe99de9162e2c21983d10af2105c2d305b76a3099ca723f9f6a169` | 标准 NSIS 安装向导（简体中文）：**可自定义安装位置**、创建桌面/开始菜单快捷方式、卸载项、生成 Uninstall.exe、完成页可立即运行 |
| `BoxProxy-Smart-PC-v1.4.4-public.zip` | 约 57.1 MB | `2cd50a822ec69fbca052d3d02164af3365bc6053ddea3a2e0794267676202173` | 免安装便携版，解压后直接运行 `BoxProxy-PC\BoxProxyPC.exe` |

## 公开版与个人版的区别（隐私处理）

公开版发布包**已移除全部个人订阅信息**：不含真实机场订阅链接/Token、不含任何账号节点、不含 `proxy_provider` 缓存、不含个人截图与自检记录。
`core/config.yaml` 为空模板（只有 `总模式 / 智能选择 / 本地直连 / 拒绝连接` 与 `MATCH → 总模式`，mixed-port `7890`、external-controller `127.0.0.1:9090`），内核仍为 mihomo Smart `alpha-smart-ff00ee3`，内置 Wintun 0.14.1。
首次启动请在「订阅」页自行添加你的 Clash/Mihomo 订阅链接或本地 Clash YAML；软件更新检查可在设置里填 `baipiao5555/BoxProxy-Smart`。

## 更新内容（v1.4.x 汇总）

- **概览**：出口策略=总模式，显示当前策略选择（如 智能选择）、当前路由分组（漏网之鱼 / GitHub / Microsoft / OpenAI / 国外电商 等）、实际节点、来源权重与出口延迟（修复延迟长期 `--` 与节点误显示为“总模式”）；待命时取最低延迟候选并显示 MATCH/漏网之鱼。
- **关闭弹框重做**：浅色 Fluent 卡片（最小化到托盘[推荐] / 退出程序 / 取消），深色 Mica 居中；可记住选择；Esc/×/取消 = 取消，Enter = 最小化到托盘。
- **设置页布局修复**：长说明文案按“文字 * + 开关 Auto”两列自动换行，不再被右侧开关/按钮遮挡。
- **应用内订阅管理**：＋ 添加（订阅链接 / `clash://` / 本地 Clash YAML）、查看节点、编辑、删除、测速、立即更新/全部更新、流量与到期、失败自动回滚。
- **节点体验**：延迟升/降/名称/收藏优先排序，测速并排序，☆ 收藏；候选列表虚拟化。
- **配置档 Profile**：多套完整配置快照（新建/应用/覆盖/删除），切换自动快照+失败回滚。
- **TUN 与开机无感 TUN**：Wintun 0.14.1；非管理员点 TUN 自动 UAC 重启；设置里高权限计划任务（ONLOGON /RL HIGHEST）实现登录自动 TUN。
- **托盘**：原生 Shell_NotifyIconW（蓝色 B，修复高完整性环境下注册失败）；悬停实时 ↓/↑ 速率；右键测速 Smart 组、快速切换策略组。
- **系统代理守护**：被其它软件改掉时自动恢复 127.0.0.1:7890 并提示（默认开，可关）。
- **WPF-UI 4.3.0 外壳**：FluentWindow + Fluent 标题栏，主题随浅/深色切换；移除 WinForms 依赖。
- **性能与启动**：长列表虚拟化（163/176/106/150 行）、移除 DropShadow、不透明背景、轮询降频、页面懒加载、内核预启动、首屏并行、启动检测改为 TCP 监听表查询（避免空端口 HTTP 等待 2–3 秒）；实测约 1.2–2 秒到首屏，WPF Tier 2。
- **更新/备份**：Smart 内核 GitHub 发布检查 + SHA-256 + 旧内核备份 + 失败回退；zip 备份恢复 + 恢复前快照 + 损坏备份自动回滚。
- **EXE 安装包**：NSIS Modern UI 2 简体中文，自定义安装目录、快捷方式、卸载项与 Uninstall.exe。

## 使用的组件

.NET 10 / WPF（MIT）· WPF-UI 4.3.0（MIT）· mihomo Smart `alpha-smart-ff00ee3` / mihomo 上游（GPL-3.0）· Wintun 0.14.1（WireGuard Prebuilt Binaries License）· LightGBM Model.bin / GeoIP/GeoSite/ASN 数据（上游发布）· Zashboard (Zash)（MIT）· NSIS 3.13（zlib/libpng）· 蓝色 B 图标与样式为本地设计。
完整许可与链接见仓库 [THIRD_PARTY_NOTICES.md](https://github.com/baipiao5555/BoxProxy-Smart/blob/main/THIRD_PARTY_NOTICES.md)。

## 已知事项

- 本机如同时运行 Clash Verge，会与「系统代理守护」互相抢系统代理；请先退出 Clash Verge 或关闭其系统代理/TUN。
- TUN 需要管理员权限；普通登录自启下 TUN 不会自动开启（需要 TUN 自启请开启设置里的「开机无感 TUN（高权限计划任务）」）。
- 公开版不包含任何节点/订阅，节点可用性取决于你自己添加的机场订阅。
- 软件由 AI 辅助生成，欢迎提 Issue 反馈问题。

## 界面预览

界面截图（概览浅/深色、智能选择、节点与策略组、配置档、分流规则、设置更新中心、关闭弹框浅/深色）已上传到仓库 `docs/screenshots/`，可直接在 [README 界面预览](https://github.com/baipiao5555/BoxProxy-Smart#界面预览) 查看。
