#Requires -Version 7.4
param([string]$Output = "$PSScriptRoot/models/粒子烟花生成.zip", [switch]$Smoke)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'Modules/Fireworks'
if ($Smoke -and !$PSBoundParameters.ContainsKey('Output')) { throw 'Choose a separate file for the test module.' }
$stage = [IO.Directory]::CreateTempSubdirectory('fireworks-').FullName
try {
    dotnet build "$src/Fireworks.csproj" -c Release "-p:ModuleSmoke=$($Smoke.IsPresent)" -o "$stage/bin/"
    if ($LASTEXITCODE) { throw 'Module build failed' }
    $Output = [IO.Path]::GetFullPath($Output)
    [IO.Directory]::CreateDirectory((Split-Path $Output)) | Out-Null
    $zip = [IO.Compression.ZipFile]::Open("$stage/module.zip", 'Create')
    try {
        foreach ($file in 'metadata.yaml','icon.svg','background.png') {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$src/$file",$file) | Out-Null
        }
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$stage/bin/Fireworks.dll",'module.dll') | Out-Null
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$PSScriptRoot/LICENSE",'LICENSE') | Out-Null
    } finally { $zip.Dispose() }
    Copy-Item -LiteralPath "$stage/module.zip" -Destination $Output -Force
    Write-Host "Module ZIP: $Output"
} finally {
    if ((Split-Path $stage -Leaf) -like 'fireworks-*' -and
        (Split-Path $stage) -eq [IO.Path]::GetTempPath().TrimEnd('\','/')) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
