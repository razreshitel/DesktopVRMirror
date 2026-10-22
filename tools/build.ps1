param([string]$Configuration = "Debug")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$ovrVer = "v2.5.1"
$ovrDir = Join-Path $root "third_party\openvr"
New-Item -ItemType Directory -Force $ovrDir | Out-Null

# fetch openvr
$files = @{
    "openvr_api.cs"  = "https://raw.githubusercontent.com/ValveSoftware/openvr/$ovrVer/headers/openvr_api.cs"
    "openvr_api.dll" = "https://raw.githubusercontent.com/ValveSoftware/openvr/$ovrVer/bin/win64/openvr_api.dll"
    "LICENSE"        = "https://raw.githubusercontent.com/ValveSoftware/openvr/$ovrVer/LICENSE"
}
foreach ($name in $files.Keys) {
    $dst = Join-Path $ovrDir $name
    if (-not (Test-Path $dst)) {
        Write-Host "Downloading $name ($ovrVer)"
        Invoke-WebRequest -Uri $files[$name] -OutFile $dst -UseBasicParsing
    }
}

dotnet build (Join-Path $root "src\DesktopVRMirror\DesktopVRMirror.csproj") -c $Configuration --nologo -v minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
