# SweetPotato Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git 可执行文件，不依赖 Java，不使用 WebUI、Gradle 或自解压启动器。**

> [下载已发布版本](https://github.com/lsfdc233/SweetPotatoClient-Manager/releases) · 源码版本以 [VERSION](VERSION) 为准。
>
> 建议先复制一份游戏实例进行试用。旧版管理器无法识别部分更新的状态，请避免在同一实例交替使用两个版本。

## 安装与升级

从 [GitHub](https://github.com/lsfdc233/SweetPotatoClient-Manager/releases/latest) 或 [Forgejo](https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater/releases) 下载。安装版运行 **SweetPotatoClient-Manager v版本号.exe**。便携版把 **SPCM-win-x64-Portable.zip** 解压到新的空目录，运行根目录的「神秘红薯管理器.exe」。

首次从 03520 等旧版迁移时，请先退出旧管理器。确认检测到的配置或选择旧版文件夹，保留旧目录直至确认新版正常。不要把便携包覆盖到旧版或游戏目录。详见 [04026 更新说明](docs/releases/v0.4.0-04026.md)。

在「更新和下载」点击 **检查管理器更新**，可对比版本、查看发布说明、取消下载、选择重启安装或本次退出时安装。默认开启启动检查及后台下载，默认不接收预览版。未选择游戏实例时仍可使用。

## 快速上手

1. 在「安装」选择已有的 SweetPotatoClient 实例，或首次安装完整整合包。
2. 打开「更新和下载」，查看推荐更新和需要确认的文件。管理器在本机按内容哈希比对 Mod，不上传本地清单。玩家自装或修改过的 Mod 默认保留。
3. 核对勾选范围和下载量，确认后才会下载所需文件。应用后可以继续处理剩余差异，即使首页已不再提示新版。
4. 需要撤销时，点击完成提示中的「预览撤销本次变更」，或从「历史与恢复」选择历史记录，确认差异后再恢复。

## 页面

| 页面 | 作用 |
|---|---|
| 首页 | 每日欢迎、启动游戏、最近 30 天的记录和可编辑磁贴 |
| 更新和下载 | 核对差异、选择新增与禁用、预览并确认恢复 |
| 历史与恢复 | 查看运行记录与 Mod 组合、创建配置备份、定位历史版本 |
| 游戏设置 | 管理内存、Java 和高级参数，通过「安装与修复」维护实例 |
| 崩溃诊断 | 本次运行、导入本地报告、查看异常链与处理建议、打开报告目录 |
| 工具 | 客户端代理（系统 Tailscale / 内嵌轻量 tsnet）、开发人员模式、PCL 配置、日志 |
| 关于 | 版本、主/备仓库、贡献者、更新检查 |

从首页启动前会保存快捷设置。离线名称、内存或高级参数校验失败时，请按提示修正后重试。

## 离线崩溃诊断

管理器启动的 Java 进程退出后会自动分析本轮证据。异常退出时从首页点「查看诊断」，或在侧栏打开「崩溃诊断」。可拖入同一次运行的 LOG、TXT、GZ 或 PCL 报告 ZIP。选择「本次运行」可回到自动结果。

异常报告保存在 `<整合包目录>/错误报告/`。ZIP 内含可用的本次日志、游戏输出、启动环境、诊断结果和模组清单。正常退出、玩家取消或手动导入不会新增 ZIP。诊断可完全离线运行，分享前请自行复核过滤后的文件。

开发者使用 PowerShell 7.4+ 执行 `./build-diagnostics.ps1` 运行专项回归并编译 WinUI 3。可附加 `-Java java` 测试真实 JVM 退出，附加 `-Report .\报告.zip` 输出脱敏摘要。详见[采集范围、规则与回归测试](docs/crash-diagnostics.md)。

## 首页和服务器列表

- 点击「编辑卡片」切换标准式、沉浸式或紧凑式，调整每日欢迎、自定义背景与压暗程度。「重播欢迎」可随时预览，点击或按 Esc 跳过。
- 标准式与沉浸式可查看最近 30 天的活跃和崩溃记录，选择日期可查看详情。紧凑式只显示启动栏。时长来自本地运行记录，包含菜单、挂机等时间，跨午夜按本地日期拆分。运行崩溃和异常退出计入崩溃数，启动失败另列。
- 「编辑布局」支持拖动排序，也可从尺寸菜单前移、后移、移除或切换 1×1、2×1、1×2、2×2。点击「保存布局」保留改动。快捷访问、冒险计划与外观设置均写入管理器配置目录下的 `home.json`。背景只记录本地路径。
- 服务器磁贴优先读游戏实例根目录的 `home-servers.json`，可随整合包分发。文件不存在时读取 Java 版 `servers.dat` 的可见条目。首页自动查询前三项中的非维护服务器，点击「全部」可查看其他服务器或刷新。查询失败仍可尝试进入。使用自定义端口时，请在地址中写明端口。

```json
[
  { "name": "生存服", "address": "play.example.org:25565", "wiki": "https://example.org/wiki" },
  { "name": "活动服", "address": "event.example.org", "maintenance": true }
]
```

`maintenance` 与 `wiki` 为可选项。维护中的服务器不能从首页进入。配置 HTTPS Wiki 后，可在「快捷访问」中勾选「服务器 Wiki」并选择要打开的地址。

## 关于页与贡献者

每次进入「关于」都会刷新 GitHub 主仓库的贡献统计，也可用卡片右上角的按钮手动刷新。按提交数从高到低排序，同分按用户名排序。绿色和红色数字分别是各周新增、删除行数的总和。进入页面时先显示随版本附带的公开排名和头像，再联网更新。请求失败时显示「版本发布时」名单，GitHub 限流时提示可重试时间。缺失的行数显示为「—」。

拖动「主要贡献者」头像墙浏览，支持触控缩放、Ctrl + 滚轮和右上角的缩放按钮。点击百分比复位，点击头像访问 GitHub 主页。

## 正版登录

玩家可直接选择浏览器登录或设备码登录。管理器内置默认的 Microsoft 公共客户端 ID。开发者可以设置环境变量 `MS_CLIENT_ID` 覆盖默认值，留空或移除后重启即可恢复默认配置。

## 界面与文件图标

管理器从 `Assets/IconPacks/Default` 选用语义匹配的图标，保留没有对应图形的系统图标。单色图标随 WinUI 主题着色，修改 SVG 或 `Views/IconPack.cs` 的映射后执行 `uv run build-icons.py` 重建字体。普通构建直接使用已提交的 `Default.ttf`。

「内容与存档」与「更新和下载」按 JAR 内声明识别模组，在文件名下展示 Minecraft 版本范围、加载器和模组版本。普通 JAR 使用 Java 图标，图片和视频尝试读取 Windows 缩略图。优先读取包内标志，缺图时按可见项查询 Modrinth 并缓存 14 天。查询只发送文件 SHA-1 或公开项目标识。待更新的 JAR 和媒体可从默认整合包仓库按提交预览，每个文件最多 24 MiB，校验 Git 对象后再使用。关闭「关于 → 本地缺少图标时从 Modrinth 获取」后仅使用本地图标与内置类型图标。

## 首次启动

首次启动不弹出配置向导。缺少路径、版本 JSON 无效、客户端 JAR 不可读或安装尚未完成时，管理器停留在安装页。输入或浏览选择 `SweetPotatoClient` 目录或其上级目录，再点击「导入已有整合包」。新安装可选择空的父目录，未完成的安装可以继续。确认重装后，原目录会在新快照准备完成时改名为同级的 `SweetPotatoClient.backup-…`，请从中手动迁回存档。导入或安装通过检查后，管理器自动进入首页并恢复导航。

安装版、便携版和裸构建共用 `%LOCALAPPDATA%\SweetPotatoClient-Manager\Data`。旧便携版用户可在首次启动时选择自己的 `Data/Config` 导入。配置为其中的 `Config/config.yaml`。只从自己的旧目录导入配置，转发时请使用原始发行包。

## 选择玩家档案

点击首页横幅的玩家名或「选择玩家档案」，选择已有档案，或在「新建档案」中选正版、第三方或离线。首页、侧栏和启动使用同一个选择。首次迁移会尝试导入旧游戏账号，不再用服务器登录名、Windows 用户名或目录名代替玩家名。首次启动不要求 AuthMe 验证。

安装版与便携版在当前 Windows 用户的 `%LOCALAPPDATA%\SweetPotatoClient-Manager` 下共享以下文件。

- `Archives/<玩家名>.json` 保存身份、UUID 和皮肤文件名。登录令牌由 Windows DPAPI 按用户加密。更换电脑后请重新登录，勿转发个人数据。
- `Skins` 保存 PNG 和模型信息。点击档案旁的编辑键，进入「修改皮肤」，选择或添加皮肤。在线档案上传成功后才切换引用，刷新时会覆盖同名玩家 PNG。删除档案会保留皮肤。在库中删除皮肤会解除相关档案的引用。
- `Config/install.json` 记录安装位置、开始与完成时间、提交、步骤、进度及下载来源和平均速度。返回安装页后点「继续安装」，管理器会校验暂存文件，只补缺项。若上次中断在运行库阶段，会复用已完成的整合包快照。

## 首次准备 Minecraft

选择 `FWQ` 安装会生成 `FWQ/SweetPotatoClient` 和 `FWQ/.minecraft`。前者保存整合包、存档和模组，后者保存运行环境。管理器按内置 SHA-256 清单检查 110 个运行库，优先从整合包内的 `NeoForge-21.1.264/libraries` 释放缺少的文件。旧快照缺件时从整合包仓库补齐。安装器 JAR 只作归档，不再执行。运行库安装失败后，可在同一目录重试。

独立实例首次启动自动补全缺少的支持库、资源索引和非音乐资源。已有 `.minecraft/versions/SweetPotatoClient` 复用上层游戏目录。可以指定本机完整的 assets 目录。音乐和唱片仅使用已有文件，普通模式下缺失不会阻止启动。未完成的下载下次会重新检查。Java 进程启动失败时请查看「游戏设置 → 本次运行与日志」。

感谢龙腾猫跃及 PCL-CE 社区。资源索引和安装步骤参考 [PCL-CE](https://github.com/PCL-Community/PCL-CE) 的少量实现，本项目独立编写，与 PCL 团队无隶属关系。

## 安装和按需更新

管理器与整合包分别检查更新。启动发现新版后会在欢迎动画结束或跳过时直接显示更新窗口。选择「下次提醒我」会关闭窗口并继续启动时的整合包检查。下拉菜单可以忽略这一版，手动入口仍可下载。版本信息、自动重启和后台下载的区别见[管理器更新说明](docs/manager-update.md)。

首次安装通过内置 Git smart HTTP v2 获取完整快照。正常打开「更新和下载」会重新扫描差异，按选中项下载。启动时的整合包提醒只比较上次成功应用的目标提交与当前上游提交。检查期间可以使用侧栏切换页面。

### 确认前先看操作范围

| 操作 | 会处理哪些文件 |
|---|---|
| 行内新增或禁用 | 仅当前一项，保留其他勾选 |
| 应用本组已选 | 仅本组符合当前筛选条件的已选项 |
| 应用全部已选 | 所有分组的已选项，包含被筛选隐藏或折叠的项目。可先点「查看已选」核对 |

- 新增与禁用可以独立选择。名称相似只提示可能关联。只新增时请检查是否会同时加载两个版本。同名路径已被占用时，需要同时勾选禁用旧文件或先腾出路径。
- 版本说明直接引用上游 Git 提交原文。涉及多个文件或无法明确归属的说明放在本次更新概览。
- 可选择仅忽略本次发布或持续忽略。通过「更多 → 忽略管理」取消规则。

### 备份与恢复

禁用会将 Mod 移出加载目录，原件保存在实例的 `.sweetpotato/updates/` 下。单个文件可从详情中的「历史」预览恢复。手动删除且没有缓存或下载来源的文件无法还原。

「历史与恢复 → 创建备份」可备份游戏选项、Mod 配置和光影设置。「更新和下载 → 更多」提供手动完整性检查。配置备份不包含世界存档。普通更新失败时会保留已校验的下载。

详见[更新中心的行为、状态文件和测试](docs/update-center.md)。

## 远程仓库与管理器更新

主仓库：

```text
https://github.com/lsfdc233/SweetPotatoClient-Manager
```

备用：

```text
https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater
```

国内加速：

```text
https://gh-proxy.com/
```

管理器通过 GitHub 原站和 gh-proxy.com 同时检查版本，在通过签名校验的结果中选择较新版本。下载完整包或差分包时也会同时连接两条线路，较快的一路继续下载。如果传输中断或校验失败，管理器会尝试另一条线路。

如果两条线路都不可用，可点击「关于 → 备用仓库 · Forgejo」，再从仓库的发布页手动下载管理器。Forgejo 不参与管理器自动更新。整合包更新仍使用原有仓库。

## 构建开发版

编译管理器时，`build-contributors.ps1` 通过 GitHub API 分页读取所有公开贡献者，并下载头像。需要 PowerShell 7.4+ 和网络连接。本机优先使用 GitHub CLI 已登录的账号，CI 使用仓库只读的 `GH_TOKEN`。也支持匿名请求。凭据不写入客户端，获取名单或头像失败时停止构建，避免发布空白头像墙。

在 Windows 上安装 .NET 10 SDK，切换到 `main` 分支后，在项目根目录运行以下命令。

```powershell
dotnet build SweetPotatoClient-Manager.csproj -c Release -p:Platform=x64 -r win-x64
dotnet run --project Tests/Updates.Tests.csproj -c Release
```

运行 `bin/Release/net10.0-windows10.0.19041.0/win-x64/SweetPotato Manager.exe` 即可试用。测试使用临时实例和模拟下载源，窗口测试需要可用的 Windows 桌面。向 `main` 提交或发起 PR 时，CI 先运行回归，再检查未签名便携 ZIP 的程序、代理组件、许可和隐私文件，并生成 SHA-256。此流程不会创建 Release。

真实整包验收请使用专门的空目录，以下命令会联网安装整合包并用测试身份启动游戏。第二条命令复用本机已准备好的资源，退出游戏后返回进程退出码。

```powershell
dotnet run --project Tests/Updates.Tests.csproj -c Release -- --verify-install D:\QA\FWQ\SweetPotatoClient D:\QA\state
$java = (Get-ChildItem 'D:\QA\FWQ\SweetPotatoClient\jdk*\bin\javaw.exe' | Select-Object -First 1).FullName
dotnet run --project Tests/Updates.Tests.csproj -c Release -- --verify-launch D:\QA\FWQ\SweetPotatoClient $java 5120
```

## 构建 Velopack 发行包

使用 PowerShell 7.4+、.NET 10 SDK、Windows SDK 和 Inno Setup 6.3+。先运行 `dotnet tool install --global vpk --version 1.2.161`，再运行 `./build.ps1 -Unsigned` 测试打包。正式签名、差分基包、发布与恢复步骤见 [管理器更新](docs/manager-update.md)。

## 文档

- [更新中心行为与测试](docs/update-center.md)
- [WinUI 交互与视觉规范](docs/DESIGN.md)
- [服务器登录与 Cookie 协议](docs/server-auth.md)
- [客户端代理（Tailscale / Headscale）](docs/client-proxy.md)
- [docs/README.md](docs/README.md)
- [docs/technical.md](docs/technical.md)
- [docs/changelog.md](docs/changelog.md)
- [docs/development-rules.md](docs/development-rules.md)
- [docs/handoff.md](docs/handoff.md)
