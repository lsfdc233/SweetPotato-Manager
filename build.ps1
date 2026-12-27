#Requires -Version 7.4
param(
    [switch]$Unsigned,
    [string]$VpkPath = 'vpk',
    [string]$PreviousFull,
    [string]$Output,
    [string]$IsccPath
)
& "$PSScriptRoot/build-installer.ps1" @PSBoundParameters
