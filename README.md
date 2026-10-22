# DesktopVRMirror

VR desktop overlay for SteamVR (monitors and windows in VR, hand anchors, laser input, keyboard, wrist watch, PC monitoring). Target: Pico 4 Ultra via Pico Connect, tested with VRChat.

## Build

Requirements: Windows 11, .NET 8 SDK, SteamVR.

```powershell
tools\build.ps1   # downloads openvr_api, builds
tools\run.ps1     # runs the app
```

Development without a headset: `tools\nulldriver-on.ps1` (SteamVR null driver), revert with `tools\nulldriver-off.ps1`.

Plan (in Russian): `ПЛАН.md`.
