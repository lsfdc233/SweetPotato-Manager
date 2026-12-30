#Requires -Version 7.4
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
# MSBuild may launch PowerShell with the system OEM code page. gh emits UTF-8.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$OutputEncoding = [Console]::OutputEncoding
$repo = 'repos/lsfdc233/SweetPotatoClient-Manager'
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force $Output | Out-Null

# Only GitHub API requests use the build credential. Avatar downloads never receive it.
$useCli = $false
if (Get-Command gh -ErrorAction SilentlyContinue) {
    gh auth status --hostname github.com *> $null
    $useCli = $LASTEXITCODE -eq 0
}
function Get-GitHubData([string]$Endpoint) {
    if ($useCli) {
        $raw = gh api --hostname github.com $Endpoint
        if ($LASTEXITCODE) { throw "GitHub API failed for $Endpoint" }
        return ($raw -join [Environment]::NewLine | ConvertFrom-Json)
    }
    $headers = @{ 'User-Agent' = 'SPCM-Build' }
    if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
    Invoke-RestMethod "https://api.github.com/$Endpoint" -Headers $headers -TimeoutSec 25 -MaximumRetryCount 1
}

$users = @{}
for ($page = 1; ; $page++) {
    $items = @(Get-GitHubData "$repo/contributors?per_page=100&page=$page" | ForEach-Object { $_ })
    foreach ($item in $items) {
        if ($item.id -gt 0 -and $item.login) { $users[[long]$item.id] = $item }
    }
    if ($items.Count -lt 100) { break }
}
if (!$users.Count) { throw 'GitHub returned an empty list of contributors.' }

$stats = @{}
for ($attempt = 0; $attempt -lt 4; $attempt++) {
    try {
        foreach ($row in (Get-GitHubData "$repo/stats/contributors")) {
            if (!$row.author.id) { continue }
            $id = [long]$row.author.id
            $stats[$id] = $row
            if (!$users.ContainsKey($id)) { $users[$id] = $row.author }
        }
    } catch { Write-Warning 'GitHub statistics unavailable. Using the complete contributors list.'; break }
    if ($stats.Count) { break }
    Start-Sleep -Seconds (1 + $attempt)
}

$rows = foreach ($id in $users.Keys) {
    $user = $users[$id]
    $login = $user.login
    if ($login -notmatch '^[a-z0-9-]{1,39}(\[bot\])?$') { throw 'Unexpected GitHub login' }
    $name = $login
    try {
        $profile = Get-GitHubData "users/$([uri]::EscapeDataString($login))"
        if ($profile.id -eq $id -and $profile.name) { $name = $profile.name }
    } catch { Write-Warning "Using GitHub login for $login" }
    # A reset before the HTTP response (e.g. TLS EOF) can bypass MaximumRetryCount.
    for ($retry = 0; ; $retry++) {
        try {
            $avatar = Invoke-WebRequest "https://avatars.githubusercontent.com/u/$($id)?s=192" -TimeoutSec 25 -MaximumRetryCount 2
            break
        } catch [System.Net.Http.HttpRequestException], [System.IO.IOException] {
            if ($retry -ge 2 -or $_.Exception.Response) { throw }
            Start-Sleep -Seconds ($retry + 1)
        }
    }
    $extension = switch ($avatar.Headers['Content-Type'][0]) {
        'image/jpeg' { 'jpg' }
        'image/png' { 'png' }
        default { throw "Unsupported avatar for $login" }
    }
    if (!$avatar.RawContentLength -or $avatar.RawContentLength -gt 2MB) { throw "Unexpected avatar size for $login" }
    [IO.File]::WriteAllBytes("$Output/$id.$extension", $avatar.Content)
    $stat = $stats[$id]
    [pscustomobject]@{
        Id = $id
        Login = $login
        Name = $name
        Commits = if ($stat) { $stat.total } else { $user.contributions }
        Added = if ($stat.weeks) { [long]($stat.weeks | Measure-Object a -Sum).Sum }
        Removed = if ($stat.weeks) { [long]($stat.weeks | Measure-Object d -Sum).Sum }
        AvatarExtension = $extension
    }
}
$ordered = @($rows | Sort-Object @{ Expression = 'Commits'; Descending = $true }, Login)
ConvertTo-Json -InputObject $ordered -Depth 3 | Set-Content "$Output/Contributors.json" -Encoding utf8NoBOM
$ordered | ForEach-Object { "$($_.Id).$($_.AvatarExtension)" } | Set-Content "$Output/avatars.txt" -Encoding utf8NoBOM
Write-Host "GitHub contributors: $($ordered.Count) public profiles and avatars, $($stats.Count) statistics."
