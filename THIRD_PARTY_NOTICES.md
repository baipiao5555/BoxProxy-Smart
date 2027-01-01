# 第三方组件与许可声明 / Third-Party Notices

BoxProxy Smart 本体源码采用 MIT 许可（见 `LICENSE`）。发布包（portable zip / EXE 安装包）中附带了下列第三方组件，它们分别遵循各自许可；本项目与这些项目没有隶属关系，也未获得其官方背书。

| 组件 | 版本/来源 | 用途 | 许可 |
|---|---|---|---|
| .NET 10 / WPF (WindowsDesktop) | Microsoft, https://github.com/dotnet/wpf | 原生 Windows 界面框架 | MIT |
| WPF-UI | 4.3.0, https://github.com/lepoco/wpfui | FluentWindow / TitleBar / 主题与控件资源 | MIT |
| mihomo Smart | vernesong/mihomo, `alpha-smart-ff00ee3`, https://github.com/vernesong/mihomo | 代理内核（Smart 策略组、LightGBM 选路） | GPL-3.0 |
| mihomo（上游） | MetaCubeX/mihomo, https://github.com/MetaCubeX/mihomo | 内核基础项目 | GPL-3.0 |
| Wintun | 0.14.1, WireGuard LLC, https://www.wintun.net/ | Windows TUN 虚拟网卡驱动 | WireGuard LLC Prebuilt Binaries License（随包附 `core/wintun-LICENSE.txt`） |
| LightGBM Model (`Model.bin`) | vernesong/mihomo LightGBM-Model release | Smart 选路的 LightGBM 模型 | 随 mihomo 项目发布，按上游条款 |
| GeoIP / GeoSite / ASN 数据 | MetaCubeX/meta-rules-dat、MaxMind GeoLite2 等 | 规则与地理数据 | 上游各自许可（GeoLite2 为 MaxMind 许可，规则集为上游开源许可） |
| Zashboard (Zash) 前端静态资源 | https://github.com/Zephyruso/zashboard | 控制面板 Web UI（`core/webroot/Zash`） | MIT |
| NSIS | 3.13, https://nsis.sourceforge.io/ | EXE 安装向导（`installer/installer_public.nsi`） | zlib/libpng 许可 |

说明：
- `mihomo` 为 GPL-3.0，二进制随发布包分发；其完整源码见上游仓库。
- `Wintun` 再分发遵循随包附带的 `core/wintun-LICENSE.txt`（不得逆向/修改二进制等限制）。
- 公开发布包中**不包含**任何机场订阅、节点、Token 或缓存；`core/config.yaml` 为空模板（仅 DIRECT / 本地直连 / 拒绝连接）。
- 若你是上述任一项目的作者并认为本项目的使用/署名方式需要调整，请提 Issue 联系。
