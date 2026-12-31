#Requires -Version 7.4
param(
    [string]$Target = (Join-Path $PSScriptRoot 'dist/SweetPotatoClient-Manager'),
    [switch]$Zip
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$Target = [IO.Path]::GetFullPath($Target)
if (Test-Path -LiteralPath $Target) { throw "请先另存已有目录，避免覆盖用户数据：$Target" }
New-Item -ItemType Directory -Path $Target | Out-Null
# WinUI 的 XBF 输出需要尾部目录分隔符。
dotnet build SweetPotatoClient-Manager.csproj -c Release -r win-x64 -o "$Target/"
if ($LASTEXITCODE) { throw 'Build failed' }
Copy-Item legal (Join-Path $Target 'legal') -Recurse
$paths = Get-ChildItem -LiteralPath $Target -Force -Recurse | ForEach-Object { [IO.Path]::GetRelativePath($Target, $_.FullName) }
if ($paths -match '(^|[\\/])(Data|Config|signing|proxy|temp|错误报告|crash-reports|output|Other Projects)([\\/]|$)|\.(pfx|key|log|yaml|tmp)$|(^|[\\/])(home|account)\.json$') {
    throw 'Local data found in staging directory'
}
foreach ($name in 'LICENSE','NOTICE','ACKNOWLEDGEMENTS.md','licenses/repositories.json','Views/LicenseWindow.xbf','Views/ToolsPage.xbf','Microsoft.Graphics.Canvas.dll','Microsoft.Graphics.Canvas.Interop.dll','Assets/IconPacks/Default/GitHub.svg','App.xbf','MainWindow.xbf','Views/LaunchPage.xbf','Views/CrashPage.xbf','Views/ManagerUpdateWindow.xbf','Markdig.dll','legal/Markdig.LICENSE.txt','SweetPotato Manager.exe','Recovery.exe') {
    if (!(Test-Path -LiteralPath (Join-Path $Target $name))) { throw "Missing $name" }
}
if ($Zip) {
    # 只用于本机构建检查，不作为正式便携包或自更新源。
    [IO.Compression.ZipFile]::CreateFromDirectory($Target, "$Target-build.zip")
}
Write-Host "Clean build: $Target"
