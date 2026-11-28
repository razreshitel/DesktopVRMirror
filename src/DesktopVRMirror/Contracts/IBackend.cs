using System.Numerics;

namespace DesktopVRMirror.Contracts;

// null = unchanged
public sealed record OverlayPatch(
    string Id,
    bool? Enabled = null,
    float? WidthMeters = null,
    float? Alpha = null,
    float? Curvature = null,
    CropRect? Crop = null,
    bool? Cursor = null,
    bool? Locked = null,
    bool? ClickThrough = null,
    bool? Hidden = null,
    bool? GazeFade = null,
    float? GazeFadeMin = null,
    AnchorKind? Anchor = null,
    HandPreset? Preset = null,
    Vector3? Position = null,
    Vector3? RotationDeg = null,
    bool? WristTurnOnly = null,
    float? WristAngleDeg = null);

public static class Limits
{
    public const float WidthMin = 0.1f, WidthMax = 20f;
    public const float AlphaMin = 0.05f, AlphaMax = 1f;
    public const float CurvatureMin = 0f, CurvatureMax = 1f;
    public const float HandOffsetMax = 0.5f;
    public const float HeadOffsetMax = 3f;
    public const float WorldOffsetMax = 20f;
    public const float WristAngleMin = 10f, WristAngleMax = 90f;
}

public interface IBackend
{
    AppState State { get; }
    ActionRegistry Actions { get; }

    // creates or removes the monitor overlay
    void SetMonitorEnabled(string monitorId, bool enabled);

    // new overlay in front of the user
    void AddWindow(string windowId);

    // removes window overlay, disables monitor overlay
    void RemoveOverlay(string overlayId);

    void UpdateOverlay(OverlayPatch patch);

    // menu order only, not VR
    void SetOverlayListOrder(IReadOnlyList<string> overlayIds);

    // mirror to the other hand
    void SwapHand(string overlayId);

    // keep current world pose, anchor World
    void DetachToWorld(string overlayId);

    // 1 m in front of the user
    void ResetPosition(string overlayId);

    // turn to face the user, keep position
    void FaceMe(string overlayId);

    void SetInputOptions(InputOptions options);

    void SetWatch(WatchSettings watch);

    // user presets keep layout and position on the hand
    void SaveWatchPreset(string name);
    void DeleteWatchPreset(string name);

    // watch page switch
    void SetWatchPage(int page);

    void SetKeyboard(KeyboardSettings keyboard);

    void ShowKeyboard(bool show);

    // characters via Unicode input, layout independent
    void TypeText(string text);

    // mic dictation start or stop
    void ToggleDictation();

    // remove last dictated phrase
    void UndoDictation();

    // physical key by web code (KeyA, ShiftLeft, F5...), held keys repeat
    void Key(string code, bool down);

    // KLID like 00000419, applied to the target window
    void SetWindowsLayout(string klid);

    void SetQuality(QualitySettings quality);

    // UAC prompt; input into admin windows
    void StartElevatedHelper();

    // current overlays and placement under a name (overwrites)
    void SaveLayout(string name);
    void LoadLayout(string name);
    void DeleteLayout(string name);

    // load this layout whenever the app starts; null name removes the binding
    void SetAutoLayout(string appKey, string? layoutName);

    void SetMonitor(MonitorSettings monitor);

    void DismissToast(long id);

    // local toast, e.g. from the UI
    void ShowToast(Toast toast);

    void SetTheme(string themeId);

    // SlimeVR server reset, delay from its settings
    void SlimeReset(SlimeResetKind kind);

    // false: SlimeVR stops sharing trackers to SteamVR and VRChat OSC
    void SetSlimeSending(bool on);

    // SlimeVR pause: body frozen, follows head
    void SetSlimePaused(bool paused);

    void SetRoom(RoomSettings room);

    // start or finish floor measuring
    void RoomFloor(bool cancel = false);

    // start or finish wall drawing
    void RoomDraw();

    // last stroke, or restore after clear
    void RoomUndo();

    void RoomClear();
}
