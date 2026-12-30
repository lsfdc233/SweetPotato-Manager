#Requires -Version 7.4
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$directory = Join-Path $PSScriptRoot licenses
$source = Join-Path $directory repositories.json
$known = @{}
if (Test-Path -LiteralPath $source) {
    $known += Get-Content -LiteralPath $source -Raw | ConvertFrom-Json -AsHashtable
}

function Get-PublicRepository([string]$remote) {
    if ($remote -match '^[^/@:]+@([^/:]+):(.+)$') { $remote = "https://$($Matches[1])/$($Matches[2])" }
    $uri = $null
    if (![Uri]::TryCreate($remote, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -notin 'https','http','ssh','git' -or $uri.HostNameType -ne 'Dns' -or $uri.IsLoopback) { return }
    $path = $uri.AbsolutePath.TrimEnd('/') -replace '\.git$',''
    if ($path -notmatch '^/[\w.-]+(?:/[\w.-]+)+$') { return }
    $hostName = if ($uri.Scheme -eq 'https') { $uri.Authority } else { $uri.Host }
    "https://$hostName$path"
}

# A clean checkout has the reviewed fallback map but no third-party worktrees.
$map = [ordered]@{}
$projects = Join-Path $PSScriptRoot 'Other Projects'
foreach ($file in Get-ChildItem -LiteralPath $directory -File | Sort-Object Name) {
    if ($file.Extension -notin '.md','.txt','.markdown') { continue }
    $name = $file.BaseName
    $repo = Join-Path $projects $name
    $url = $null
    if ((Test-Path -LiteralPath (Join-Path $repo '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
        $remote = git -C $repo config --local --get remote.origin.url
        if ($LASTEXITCODE -eq 0) { $url = Get-PublicRepository $remote }
    }
    if (!$url) { $url = Get-PublicRepository $known[$name] }
    if ($url) { $map[$name] = $url }
}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Output))) | Out-Null
$map | ConvertTo-Json | Set-Content -LiteralPath $Output -Encoding utf8NoBOM
exit 0
