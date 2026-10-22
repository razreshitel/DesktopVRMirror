$ErrorActionPreference = "Stop"
$steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam").SteamPath -replace '/', '\'
$file = Join-Path $steam "config\steamvr.vrsettings"
$backup = "$file.dvrm-backup"

if (Get-Process vrserver -ErrorAction SilentlyContinue) { throw "SteamVR is running, close it first" }
if (-not (Test-Path $backup)) { Copy-Item $file $backup }

$json = Get-Content $file -Raw | ConvertFrom-Json
function Set-Prop($obj, $name, $value) {
    if ($obj.PSObject.Properties[$name]) { $obj.$name = $value } else { $obj | Add-Member -NotePropertyName $name -NotePropertyValue $value }
}
if (-not $json.PSObject.Properties["steamvr"]) { $json | Add-Member -NotePropertyName steamvr -NotePropertyValue ([pscustomobject]@{}) }
if (-not $json.PSObject.Properties["driver_null"]) { $json | Add-Member -NotePropertyName driver_null -NotePropertyValue ([pscustomobject]@{}) }
Set-Prop $json.steamvr "requireHmd" $false
Set-Prop $json.steamvr "forcedDriver" "null"
Set-Prop $json.steamvr "activateMultipleDrivers" $true
Set-Prop $json.driver_null "enable" $true
Set-Prop $json.driver_null "renderWidth" 1920
Set-Prop $json.driver_null "renderHeight" 1080
Set-Prop $json.driver_null "windowWidth" 1920
Set-Prop $json.driver_null "windowHeight" 1080
Set-Prop $json.driver_null "displayFrequency" 90

$json | ConvertTo-Json -Depth 20 | Set-Content $file -Encoding utf8
Write-Host "Null driver on. Backup: $backup"
