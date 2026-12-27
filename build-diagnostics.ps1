#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$Report,
    [string]$Java,
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Report) { $Report = (Resolve-Path -LiteralPath $Report).ProviderPath }
if ($Java) { $Java = (Get-Command $Java -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
Push-Location $PSScriptRoot
try {
    $options = @()
    if ($NoRestore) { $options += '--no-restore' }
    dotnet build Tests/Updates.Tests.csproj -c Release @options
    $tests = 'Tests/bin/Release/net10.0/Updates.Tests.dll'
    dotnet $tests --crash-tests
    if ($Java) { dotnet $tests --java-crash-test $Java }
    dotnet build SweetPotatoClient-Manager.csproj -c Release -r win-x64 @options
    if ($Report) { dotnet $tests --diagnose $Report }
} finally {
    Pop-Location
}
