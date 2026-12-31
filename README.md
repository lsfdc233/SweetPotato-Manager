# SweetPotato-Manager

![Platform](https://img.shields.io/badge/Platform-Windows-0078D4)
![UI](https://img.shields.io/badge/UI-WinUI%203-512BD4)
![Language](https://img.shields.io/badge/Language-C%23-239120)
![License](https://img.shields.io/badge/License-GPL--3.0--only-blue)
[![Release](https://img.shields.io/github/v/release/lsfdc233/SweetPotatoClient-Manager)](https://github.com/lsfdc233/SweetPotatoClient-Manager/releases)

SweetPotatoClient 的 Windows 原生管理器，基于 WinUI 3、C# 与 .NET 构建。

提供整合包安装、增量更新、游戏启动、内容管理、历史恢复、离线崩溃诊断及客户端网络代理功能。

**不使用 Git 可执行文件，不依赖 Java 运行管理器本身，不使用 WebUI、Gradle 或自解压启动器。**

> [下载已发布版本](https://github.com/lsfdc233/SweetPotatoClient-Manager/releases) · 源码版本以 [VERSION](VERSION) 为准。

## 快速上手

1. 在「安装」选择已有的 SweetPotatoClient 实例，或首次安装完整整合包。
2. 打开「更新和下载」，查看推荐更新和需要确认的文件。管理器在本机按内容哈希比对 Mod，不上传本地清单。玩家自装或修改过的 Mod 默认保留。
3. 核对勾选范围和下载量，确认后才会下载所需文件。应用后可以继续处理剩余差异，即使首页已不再提示新版。
4. 需要撤销时，点击完成提示中的「预览撤销本次变更」，或从「历史与恢复」选择历史记录，确认差异后再恢复。

## 功能页面

| 页面 | 作用 |
|---|---|
| 首页 | 每日欢迎、启动游戏、最近 30 天的记录和可编辑磁贴 |
| 更新和下载 | 核对差异、选择新增与禁用、预览并确认恢复 |
| 历史与恢复 | 查看运行记录与 Mod 组合、创建配置备份、定位历史版本 |
| 游戏设置 | 管理内存、Java 和高级参数，通过「安装与修复」维护实例 |
| 崩溃诊断 | 本次运行、导入本地报告、查看异常链与处理建议、打开报告目录 |
| 工具 | 安装和运行 [WinUI 3 工具模块](docs/modules.md)，粒子烟花支持导出 SweetPotato-Fireworks 的 `.spfw` 定义和 APNG |
| 关于 | 版本、主/备仓库、贡献者、更新检查 |

## 页面与设置

按 `Ctrl+F` 聚焦标题栏。输入「Java」或「内存」，可根据结果下方的位置找到对应设置。在「更新和下载」与「历史与恢复」中，搜索只筛选当前列表。

「游戏设置 → 启动设置」按用途分组。开启「指定窗口尺寸」后可填写宽度和高度。窄窗口会将较宽的输入框移到说明下方。登录服务器位于「关于」。在「工具 → 添加模块」可导入 ZIP。

在 Windows 桌面运行 `pwsh -NoProfile -File Tests/NavigationSmoke.ps1` 可用临时实例检查实际界面。详见[布局约定和设计参考](docs/DESIGN.md)。

## 离线崩溃诊断

管理器启动的 Java 进程退出后会自动分析本轮证据。异常退出时从首页点「查看诊断」，或在侧栏打开「崩溃诊断」。可拖入同一次运行的 LOG、TXT、GZ 或 PCL 报告 ZIP。选择「本次运行」可回到自动结果。

异常报告保存在 `<整合包目录>/错误报告/`。ZIP 内含可用的本次日志、游戏输出、启动环境、诊断结果和模组清单。

正常退出、玩家取消或手动导入不会新增 ZIP。诊断可完全离线运行，分享前请自行复核过滤后的文件。

开发者使用 PowerShell 7.4+ 执行 `./build-diagnostics.ps1` 运行专项回归并编译 WinUI 3。可附加 `-Java java` 测试真实 JVM 退出，附加 `-Report .\报告.zip` 输出脱敏摘要。

详见[采集范围、规则与回归测试](docs/crash-diagnostics.md)。

## 界面与文件图标

管理器从 `Assets/IconPacks/Default` 选用语义匹配的图标，保留没有对应图形的系统图标。

单色图标随 WinUI 主题着色，修改 SVG 或 `Views/IconPack.cs` 的映射后执行 `uv run build-icons.py` 重建字体。普通构建直接使用已提交的 `Default.ttf`。

「内容与存档」与「更新和下载」按 JAR 内声明识别模组，在文件名下展示 Minecraft 版本范围、加载器和模组版本。

普通 JAR 使用 Java 图标，图片和视频尝试读取 Windows 缩略图。优先读取包内标志，缺图时按可见项查询 Modrinth 并缓存 14 天。查询只发送文件 SHA-1 或公开项目标识。

待更新的 JAR 和媒体可从默认整合包仓库按提交预览，每个文件最多 24 MiB，校验 Git 对象后再使用。

关闭「关于 → 文件预览 → 在线获取项目图标」后仅使用本地图标与内置类型图标。

## 数据存储与配置迁移

安装版、便携版和裸构建共用以下数据目录：

`%LOCALAPPDATA%\SweetPotatoClient-Manager\Data`

旧便携版用户可在首次启动时选择自己的 `Data/Config` 导入。配置文件为其中的 `Config/config.yaml`。

只从自己的旧目录导入配置，转发时请使用原始发行包。

## 开发文档

- [更新中心行为与测试](docs/update-center.md)
- [WinUI 交互与视觉规范](docs/DESIGN.md)
- [服务器登录与 Cookie 协议](docs/server-auth.md)
- [客户端代理（Tailscale / Headscale）](docs/client-proxy.md)
- [文档索引](docs/README.md)
- [技术架构](docs/technical.md)
- [更新日志](docs/changelog.md)
- [开发规范](docs/development-rules.md)
- [开发交接文档](docs/handoff.md)

## 参与贡献

欢迎通过 Issue 和 Pull Request 参与项目开发，包括功能实现、缺陷修复、性能优化、界面设计、文档完善及软件测试。

提交代码前，请阅读[开发规范](docs/development-rules.md)。

- [提交问题与功能建议](https://github.com/lsfdc233/SweetPotatoClient-Manager/issues)
- [参与代码贡献](https://github.com/lsfdc233/SweetPotatoClient-Manager/pulls)

## 贡献者

感谢所有参与 SweetPotato-Manager 开发、维护与持续改进的贡献者。

<a href="https://github.com/lsfdc233/SweetPotatoClient-Manager/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=lsfdc233/SweetPotatoClient-Manager" alt="Contributors" />
</a>

[查看完整贡献者名单](https://github.com/lsfdc233/SweetPotatoClient-Manager/graphs/contributors)

## 特别鸣谢

感谢以下开源项目及其开发者、维护者与社区贡献者为本项目提供技术参考和设计灵感。

| 项目 | 许可证 |
|---|---|
| Starward | MIT |
| [PCL-CE](https://github.com/PCL-Community/PCL-CE) | Apache-2.0 |
| [Tailscale](https://github.com/tailscale/tailscale) | BSD-3-Clause |
| SukiSU | GNU GPL |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | [MIT](licenses/PowerToys.txt) |

特别感谢龙腾猫跃及 PCL-CE 社区。资源索引和安装步骤参考了 PCL-CE 的少量实现。

本项目贡献者展示板块的视觉设计灵感来源于 SukiSU。

设置分组、响应式操作行和标题栏搜索参考了 Microsoft PowerToys 的 [Settings UI](https://github.com/microsoft/PowerToys/tree/main/src/settings-ui)。详见[界面设计与实现](docs/DESIGN.md)。

SweetPotato-Manager 为独立开发的开源项目，与上述项目及其开发团队不存在官方隶属、认可或赞助关系。

完整鸣谢信息参见 [ACKNOWLEDGEMENTS.md](ACKNOWLEDGEMENTS.md)。

## 开源许可证

从「关于 → 查看许可证」可以离线阅读 `LICENSE`、`ACKNOWLEDGEMENTS.md`、`NOTICE` 和 `licenses/` 中的参考项目许可。点击项目右侧的回形针会在浏览器中打开仓库。

新增参考项目时，将许可原文保存为 `licenses/<项目名>.txt` 或 `.md`，把仓库检出到 `Other Projects/<项目名>`。在 Windows 上构建时按文件名匹配本地 Git 的 `origin`，缺失时使用 [源码映射](licenses/repositories.json)。运行 `pwsh -File ./build-licenses.ps1 -Output licenses/repositories.json` 可以刷新源码映射，提交前请检查生成的地址是否适合公开。普通构建只写入中间目录。

本项目采用 **GNU General Public License v3.0 only（GPL-3.0-only）** 授权。

任何人均可在遵守许可证条款的前提下使用、研究、修改和重新分发本项目。分发受 GPL 约束的衍生作品时，须遵守 GPL v3 的相应授权及源代码提供义务。

本项目引入的第三方代码、组件及资源仍遵循其适用的版权声明与许可证条款。

- [LICENSE — 完整许可证法律原文](LICENSE)
- [NOTICE — 版权及归属声明](NOTICE)
- [ACKNOWLEDGEMENTS.md — 特别鸣谢](ACKNOWLEDGEMENTS.md)

本项目按现状提供，不附带任何明示或默示的担保。具体权利、义务及责任限制以许可证法律原文为准。

---

Copyright © 2026 [LiSFeDCo\_](https://github.com/lsfdc233).

**SweetPotato-Manager · Built with WinUI 3 · Powered by Open Source**
