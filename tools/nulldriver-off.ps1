$ErrorActionPreference = "Stop"
$steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam").SteamPath -replace '/', '\'
$file = Join-Path $steam "config\steamvr.vrsettings"
$backup = "$file.dvrm-backup"

if (Get-Process vrserver -ErrorAction SilentlyContinue) { throw "SteamVR is running, close it first" }
if (-not (Test-Path $backup)) { throw "No backup at $backup" }
Move-Item $backup $file -Force
Write-Host "Null driver off, settings restored"
