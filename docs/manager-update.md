# 管理器更新与发布

## 数据与迁移

安装版通过 Inno Setup 向导调用 Velopack Setup 按用户安装，使用 `%LOCALAPPDATA%\SweetPotatoClient-Manager\Data`。便携版从根目录启动，与安装版共享当前 Windows 用户的 AppData 数据目录。旧便携版的 `Data/Config` 仅在确认导入后迁移。开发构建与安装版使用同一用户数据目录，不启用自更新。配置、账号、首页、缓存和日志放在程序替换目录外。迁移入口在首次启动、新数据目录尚无配置时显示。选择旧目录或其中的 Config，仅复制 config.yaml、account.json、home.json；校验成功后才移动暂存目录，目标非空时拒绝覆盖。旧版卸载和旧快捷方式清理由用户在验证后自行决定。

## 版本号

公开标签保留项目版本与五位构建号。Velopack 包使用主版本、次版本和去掉前导零的构建号，构建号应递增。例如 `v0.4.0-04026` 和 `v0.4.0-04027` 对应 `0.4.4026` 和 `0.4.4027`。04026 只发布安装版和便携版，04027 起附上完整更新包与签名索引。

## 检查、下载与安装

在「更新和下载」页点击固定条目「检查管理器更新」。首页的管理器更新磁贴也能打开同一个窗口。未选择游戏实例时仍可使用。启动检查与欢迎动画并行，发现新版后等待动画播放完毕或被跳过。选择「下次提醒我」会关闭窗口并继续启动时的整合包检查。下拉菜单可忽略当前版本，之后不再为该版本弹窗或自动下载。手动入口仍显示该版本，允许恢复提醒。

左侧显示当前与目标版本、架构、安装方式、通道、构建或发布时间，提供发布页面和完整更新包链接。包链接指向 Velopack 的完整 NUPKG，首次安装请使用发布页上的 EXE 或便携 ZIP。右侧用 Markdig 和 WinUI 在本机呈现 Markdown，优先取匹配版本的 Release 正文，正文为空时使用签名索引内的说明。支持标题、列表、代码、引用、GitHub 提示块与表格。禁用原始 HTML，外链仅支持 HTTPS，只有指定的 GitHub 与 Forgejo 图床可内嵌图片。更新成功后显示的本版说明内置于管理器，无需请求历史版本。

「更新设置」可调整启动检查、后台下载、接收预览版或重新检查。默认开启启动检查和后台下载，关闭预览版。自动下载不会自行重启。勾选「下载完成后自动重启安装」后主动点击「现在更新」，在窗口保持打开且校验通过时才会尝试重启安装。关闭窗口可让下载在后台继续，之后重新打开可选择「重启安装」或「本次退出时安装」。检查和下载不占用游戏任务锁。重新启动后检查同一版本时可复用校验通过的包。

ReleaseService 验证 RSA 签名、版本通道、文件名和哈希。通过 GitHub 与 Forgejo 的公开 Release API 获取候选，主站不可用时尝试加速源。只有版本及完整包 SHA-256 匹配才跨源下载。首次安装便携版没有基包，跨基线或差分失败也走全量。差分重建时 ZIP 元数据可能不同，校验签名索引中的逐文件 SHA-256 和完整文件集合。

ManagerUpdates 负责二次校验、备份、退出并交给 Velopack。游戏会话、写入任务及未处理草稿会阻止或推迟安装。退出时安装只对本次空闲退出生效。新版窗口加载后确认启动。重启安装两分钟后仍未确认会提示恢复。必要时关闭管理器，运行安装根目录的 `SPCM-Recovery/Recovery.exe`，确认后将当前程序另存并恢复上一份 current；保留用户数据。恢复后暂停后台更新，可从更新中心手动检查。首次安装未发生过应用内升级时没有上一版本快照。

## 构建与双源发布

1. 更新 VERSION、AppInfo.Version、项目版本和 docs/releases 下的同名说明。正式 Tag 为 vX.Y.Z-NNNNN，包版本为 X.Y.Z，每次正式发布必须递增。预览 Tag 可加 -preview.N。不要只增加构建序号。
2. Windows 上运行 `dotnet run --project Tests/Updates.Tests.csproj -c Release`。固定 CLI 和 SDK 为 1.2.161。CI 用 -Unsigned 构建，检查程序、恢复工具、许可、配置排除、哈希和版本，不持有签名私钥。
3. 用 PowerShell 7.4+ 运行 `./build.ps1`。该入口调用 `build-installer.ps1`，由 `publish.ps1` 在新目录构建，再用 Velopack 生成更新包、便携包与安装载荷。Inno Setup 6.3+ 编译 `SweetPotatoClient-Manager.iss` 封装安装载荷，卸载与升级由 Velopack 统一管理。编译器可通过 `-IsccPath` 指定。提供本机 signing 目录的签名材料、Windows SDK 和 .NET Framework 4 编译器。密钥须匹配客户端内置公钥。首版只有完整包；之后用 `-PreviousFull <已验签的上版完整包路径>` 生成相邻版本差分。每次使用全新的输出路径，默认 dist/releases/版本号。不要压缩使用过的目录。运行 `publish.ps1` 生成的裸构建只用于本地检查。
4. 运行 `dotnet run --project Tests/Updates.Tests.csproj -c Release -- --verify-release dist/releases/v0.4.0-04026`（替换成实际目录）。核对签名、安装升级、便携迁移、未安装游戏时的更新入口和失败恢复。
5. 两站推送相同提交和带注释 Tag；上传同一套 Setup、Portable、完整包、可选差分包、releases.win-x64.json 及其 .sig、SHA256SUMS 及其 .sig。使用草稿，核对文件大小和 SHA-256 后再公开。不要上传旧版目录更新 ZIP 或私钥。发布后运行 `dotnet run --project Tests/Updates.Tests.csproj -c Release -- --check-live-release` 验证正式索引。
