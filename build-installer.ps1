#Requires -Version 7.4
param(
    [switch]$Unsigned,
    [string]$VpkPath = 'vpk',
    [string]$PreviousFull,
    [string]$Output,
    [string]$IsccPath
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Get-PackageInventory($File) {
    $zip=[IO.Compression.ZipFile]::OpenRead($File)
    try {
        $result=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $zip.Entries) {
            if (!$entry.Name) { continue }
            $stream=$entry.Open()
            try { $result.Add($entry.FullName.Replace('\','/'),[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))) }
            finally { $stream.Dispose() }
        }
        return $result
    } finally { $zip.Dispose() }
}
$tag = (Get-Content VERSION -Raw).Trim()
if ($tag -notmatch '^v(\d+\.\d+)\.\d+-(\d{5})(-preview\.\d+)?$') { throw 'Invalid VERSION' }
# 同一公开版本的不同构建也必须能升级，保持与 ReleaseService 的映射一致。
$version = $Matches[1] + '.' + [int]$Matches[2] + $Matches[3]
if (!(Select-String -Path Services/Models.cs -SimpleMatch -Pattern "const string Version = ""$tag""") -or
    !(Select-String -Path SweetPotatoClient-Manager.csproj -SimpleMatch -Pattern "<InformationalVersion>$tag</InformationalVersion>")) {
    throw 'Version mismatch'
}
if (!$Output) { $Output = Join-Path $PSScriptRoot "dist/releases/$tag" }
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path $Output) { throw 'Choose a new empty output path' }
$stage = Join-Path $PSScriptRoot ("dist/stage-" + [guid]::NewGuid().ToString('N'))
$notes = Join-Path $PSScriptRoot "docs/releases/$tag.md"
if (!(Test-Path $notes)) { throw "Missing $notes" }
$toolVersion = (& $VpkPath -h | Out-String)
if ($LASTEXITCODE -or $toolVersion -notmatch '1\.2\.161\b') { throw 'Install vpk 1.2.161' }
if (!$IsccPath) {
    $IsccPath = @((Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe") | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if (!$IsccPath) { throw 'Install Inno Setup 6.3+ or specify -IsccPath' }
& ./publish.ps1 -Target $stage
New-Item -ItemType Directory $Output | Out-Null
$baseVersion = $null
if ($PreviousFull) {
    if ((Split-Path $PreviousFull -Leaf) -notmatch '^SPCM-(.+)-win-x64-full\.nupkg$') { throw 'Bad baseline' }
    $baseVersion = $Matches[1]
    Copy-Item -LiteralPath $PreviousFull -Destination $Output
}
$sign = @()
if (!$Unsigned) {
    $signScript = Join-Path $PSScriptRoot 'signing/sign.ps1'
    $sign = @('--signTemplate', ('pwsh.exe -NoProfile -File "' + $signScript + '" {{file}}'),
        '--signParallel','1','--signExclude','(?i)\.(dll|node|msi)$|(?:createdump|RestartAgent)\.exe$')
    $cert = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
        "$PSScriptRoot/signing/LiSFeDCo-code-signing.pfx", (Get-Content signing/password.txt -Raw).Trim(),
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    $key = [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo())
    if (!(Select-String -Path Services/ReleaseService.cs -SimpleMatch -Pattern $key)) { throw 'Signing key mismatch' }
}
& $VpkPath pack --packId SPCM --packVersion $version --channel win-x64 --runtime win-x64 --packAuthors LiSFeDCo `
    --packTitle '神秘红薯管理器' --mainExe 'SweetPotato Manager.exe' --icon icon.ico --packDir $stage `
    --releaseNotes $notes --outputDir $Output @sign
if ($LASTEXITCODE) { throw 'Velopack failed' }
$installer = Join-Path $Output 'SPCM-win-x64-Setup.exe'
$payload = "$stage-payload.exe"
Move-Item -LiteralPath $installer -Destination $payload
$installer = Join-Path $Output "SweetPotatoClient-Manager $tag.exe"
& $IsccPath /Qp "/DVeloSetup=$payload" "/DManagerVersion=$($tag.Substring(1))" "/O$Output" SweetPotatoClient-Manager.iss
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $installer)) { throw 'Inno Setup failed' }
if (!$Unsigned) { & $signScript $installer }
if ($PreviousFull) { Remove-Item -LiteralPath (Join-Path $Output (Split-Path $PreviousFull -Leaf)) }
$index = Join-Path $Output 'releases.win-x64.json'
$data = Get-Content -LiteralPath $index -Raw | ConvertFrom-Json -AsHashtable
$data.Assets = @($data.Assets | Where-Object { $_.Version -eq $version })
$full = @($data.Assets | Where-Object Type -eq Full)
if ($full.Count -ne 1) { throw 'Expected one full package' }
$data.SpcmTag = $tag
$data.SpcmBuiltAt = [DateTimeOffset]::UtcNow.ToString('o')
$data.SpcmBase = $baseVersion
$data.SpcmFiles = Get-PackageInventory (Join-Path $Output $full[0].FileName)
$data | ConvertTo-Json -Depth 10 -Compress | Set-Content $index -Encoding utf8NoBOM
$bundle = Join-Path $Output 'SPCM-win-x64-Portable.zip'
$names = (Get-PackageInventory $bundle).Keys
# The Inno payload uses the same full package as Velopack.
$documents = @('LICENSE','NOTICE','ACKNOWLEDGEMENTS.md','licenses/repositories.json','Views/LicenseWindow.xbf')
$documents += Get-ChildItem -LiteralPath licenses -File | Where-Object Extension -In '.md','.txt','.markdown' | ForEach-Object { "licenses/$($_.Name)" }
foreach ($document in $documents) {
    if ($names -notcontains "current/$document" -or !$data.SpcmFiles.ContainsKey("lib/app/$document")) {
        throw "Missing license resource: $document"
    }
}
$contributors = @(Get-Content "obj/Release/contributors/Contributors.json" -Raw | ConvertFrom-Json | ForEach-Object { $_ })
if (!$contributors.Count) { throw 'Missing contributors' }
foreach ($person in $contributors) {
    $avatar = "Assets/ContributorAvatars/$($person.Id).$($person.AvatarExtension)"
    if ($names -notcontains "current/$avatar" -or !$data.SpcmFiles.ContainsKey("lib/app/$avatar")) {
        throw "Missing offline avatar: $avatar"
    }
}
foreach ($file in 'current/SweetPotato Manager.exe','current/Views/CrashPage.xbf','current/Views/ManagerUpdateWindow.xbf',
    'current/Microsoft.Graphics.Canvas.dll','current/Microsoft.Graphics.Canvas.Interop.dll','current/Assets/IconPacks/Default/GitHub.svg',
    'current/Markdig.dll','current/legal/Markdig.LICENSE.txt','current/Recovery.exe','current/Velopack.dll','current/Assets/spcm-tsnet.exe',
    'current/Views/AboutPage.xbf','current/Assets/IconPacks/Default/refresh-cw.svg','current/Assets/IconPacks/Default/arrow-up-narrow-wide.svg',
    'current/Assets/IconPacks/Default.ttf','current/Assets/IconPacks/Default/Java.png','current/Assets/IconPacks/Default/LICENSE.txt',
    'current/Assets/IconPacks/Default/Minecraft-Icon.svg','current/Assets/IconPacks/Default/NeoForge.svg',
    'current/Assets/IconPacks/Default/Forge.svg','current/Assets/IconPacks/Default/Fabric.svg',
    'current/Assets/spcm-tsnet.LICENSE.txt','current/legal/privacy.html','current/legal/terms.html','Update.exe','.portable') {
    if ($names -notcontains $file) { throw "Missing $file" }
}
if ((@($names) + @($data.SpcmFiles.Keys)) -match '(^|/)(Data|Config|signing|temp|proxy|错误报告|crash-reports|output|Other Projects)/|\.(pfx|key|log|yaml|tmp)$|(^|/)(home|account)\.json$') {
    throw 'Local files found in packages'
}
if (!$Unsigned) {
    $private = [Security.Cryptography.RSASignaturePadding]::Pkcs1
    [IO.File]::WriteAllBytes("$index.sig",$rsa.SignData([IO.File]::ReadAllBytes($index),'SHA256',$private))
}
$modulePath = Join-Path $Output 'Fireworks.zip'
& ./build-module.ps1 -Output $modulePath
dotnet run --project Tests/Updates.Tests.csproj -c Release -- --spfw-example (Join-Path $Output 'festival-star.spfw')
if ($LASTEXITCODE) { throw 'SPFW export failed' }
$files = Get-ChildItem -LiteralPath $Output -File | Where-Object Name -Match '(\.exe|\.zip|\.spfw|\.nupkg|^releases\.win-x64\.json(\.sig)?)$'
$files | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.Name } |
    Set-Content (Join-Path $Output SHA256SUMS) -Encoding ascii
if (!$Unsigned) {
    [IO.File]::WriteAllBytes("$Output/SHA256SUMS.sig",$rsa.SignData([IO.File]::ReadAllBytes("$Output/SHA256SUMS"),'SHA256',$private))
    $rsa.Dispose()
    $cert.Dispose()
}
Write-Host "Finished $tag in $Output"
