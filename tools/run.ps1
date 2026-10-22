param([string]$Configuration = "Debug", [switch]$NoBuild)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
if (-not $NoBuild) { & (Join-Path $PSScriptRoot "build.ps1") -Configuration $Configuration }
$exe = Join-Path $root "src\DesktopVRMirror\bin\$Configuration\net8.0-windows10.0.22621.0\win-x64\DesktopVRMirror.exe"
Start-Process $exe
Write-Host "Log: $env:LOCALAPPDATA\DesktopVRMirror\logs\desktopvrmirror.log"
