#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$sources = @(git -C $root ls-files -- '*.cs' 'Tests/NavigationSmoke.cs.txt' 'Tests/ModuleSmoke.cs.txt')
if ($LASTEXITCODE -or !$sources.Count) { throw 'Expected project C# sources' }
foreach ($file in $sources) {
    $lines = Get-Content -LiteralPath (Join-Path $root $file) -TotalCount 2
    if ($lines[0] -cne '// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)' -or
        $lines[1] -cne '// SPDX-License-Identifier: GPL-3.0-only') {
        throw "Missing project header in $file"
    }
}
Write-Host "PASS SPDX headers on $($sources.Count) project sources and fixtures"
$work = [IO.Directory]::CreateTempSubdirectory("spcm-license-").FullName
try {
    Copy-Item "$root/build-licenses.ps1" $work
    $dir = New-Item -ItemType Directory "$work/licenses"
    '{"TailScale":"https://example.org/team/project"}' | Set-Content "$dir/repositories.json"
    'MIT License' | Set-Content "$dir/TailScale.txt","$dir/Example.md","$dir/NoLink.txt"
    $output = "$work/output/map.json"
    function Read-GeneratedMap {
        pwsh -NoProfile -File "$work/build-licenses.ps1" -Output $output
        if ($LASTEXITCODE) { throw "Link generation failed" }
        Get-Content $output -Raw | ConvertFrom-Json -AsHashtable
    }
    $map = Read-GeneratedMap
    if ($map.Count -ne 1 -or $map.TailScale -ne 'https://example.org/team/project') { throw 'Clean checkout fallback' }
    foreach ($project in 'tailscale','Example','NoLink') {
        git init -q "$work/Other Projects/$project"
        if ($LASTEXITCODE) { throw "Git fixture failed" }
    }
    git -C "$work/Other Projects/tailscale" remote add origin 'https://user:placeholder@example.org/owner/pkg.git?t=private#anchor'
    git -C "$work/Other Projects/Example" remote add origin 'git@github.com:owner/example.git'
    git -C "$work/Other Projects/NoLink" remote add origin 'file:///C:/private'
    $map = Read-GeneratedMap
    if ($map.Count -ne 2 -or $map.TailScale -ne 'https://example.org/owner/pkg' -or
        $map.Example -ne 'https://github.com/owner/example') { throw 'Origin discovery and public URL filtering' }
    Remove-Item -LiteralPath "$dir/Example.md"
    if ((Read-GeneratedMap).ContainsKey('Example')) { throw 'Stale reference after removing license' }
    Write-Host "PASS offline fallback, dynamic license discovery, sanitized HTTPS and SSH remotes"
} finally {
    if ((Split-Path $work -Leaf) -like 'spcm-license-*' -and
        (Split-Path $work) -eq [IO.Path]::GetTempPath().TrimEnd('\','/')) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
