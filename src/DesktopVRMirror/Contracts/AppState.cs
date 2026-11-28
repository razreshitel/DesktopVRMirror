namespace DesktopVRMirror.Contracts;

public enum SourceKind { Monitor, Window, Keyboard, Watch, Panel, Toast }

public enum AnchorKind { World, Head, LeftHand, RightHand }

public enum HandPreset { Custom, Watch, Forearm, Palm }

public readonly record struct CropRect(float U0, float V0, float U1, float V1)
{
    public static readonly CropRect Full = new(0, 0, 1, 1);
}

public sealed record MonitorInfo(
    string Id,
    string Name,
    int X, int Y, int Width, int Height,
    bool Primary);

public sealed record OverlayView(
    string Id,
    string Title,
    SourceKind Source,
    string SourceId,
    AnchorKind Anchor,
    bool Enabled,
    bool Visible,
    float WidthMeters,
    float Alpha,
    float Curvature,
    CropRect Crop,
    bool Locked,
    bool ClickThrough,
    int SourceWidth,
    int SourceHeight,
    float CaptureFps,
    bool Cursor)
{
    public OverlayPlacement Placement { get; init; } = OverlayPlacement.Default;

    // user turned it off, still in the active list
    public bool Hidden { get; init; }

    // fades out when not looked at
    public bool GazeFade { get; init; }
    public float GazeFadeMin { get; init; } = 0.15f;

    // false: window closed or monitor gone
    public bool SourceAvailable { get; init; } = true;
}

public enum VrConnection { Disconnected, Connecting, Connected }

public sealed record VrStatus(
    VrConnection Connection,
    string? Error,
    bool HmdPresent,
    float DisplayHz);

public sealed record AppState(
    IReadOnlyList<OverlayView> Overlays,
    IReadOnlyList<MonitorInfo> Monitors,
    VrStatus Vr,
    bool AllLocked,
    bool AllClickThrough,
    string ThemeId)
{
    public IReadOnlyList<WindowInfo> Windows { get; init; } = Array.Empty<WindowInfo>();
    public ControllerStatus Controllers { get; init; } = new(false, false);
    public bool GridView { get; init; }
    public InputStatus Input { get; init; } = InputStatus.Default;
    public WatchSettings Watch { get; init; } = WatchSettings.Default;
    public IReadOnlyList<NamedWatchPreset> WatchUserPresets { get; init; } = Array.Empty<NamedWatchPreset>();
    public KeyboardSettings Keyboard { get; init; } = KeyboardSettings.Default;
    public QualitySettings Quality { get; init; } = QualitySettings.Default;
    public MediaInfo Media { get; init; } = MediaInfo.None;
    public NotifyStatus Notify { get; init; } = NotifyStatus.Off;
    public ElevatedStatus Elevated { get; init; } = new(false, null);
    public IReadOnlyList<LayoutInfo> Layouts { get; init; } = Array.Empty<LayoutInfo>();
    public string? ActiveLayout { get; init; }
    // running SteamVR scene app, null in the SteamVR home
    public VrAppInfo? CurrentApp { get; init; }
    public PcStats Pc { get; init; } = PcStats.Empty;
    public StatsHistory History { get; init; } = StatsHistory.Empty;
    public MonitorSettings Monitor { get; init; } = MonitorSettings.Default;

    // active toasts, newest last
    public IReadOnlyList<Toast> Toasts { get; init; } = Array.Empty<Toast>();
    public KeyboardStatus KeyboardStatus { get; init; } = KeyboardStatus.Hidden;
    public WatchStatus WatchStatus { get; init; } = new(false, false, 0);
    public VrStats Stats { get; init; } = VrStats.Empty;
    public IReadOnlyList<BatteryInfo> Batteries { get; init; } = Array.Empty<BatteryInfo>();
    public AdbState Adb { get; init; } = AdbState.Off;
    public SlimeStatus Slime { get; init; } = SlimeStatus.Off;

    // last window the laser was on
    public string? SelectedOverlayId { get; init; }
    public bool AllHidden { get; init; }

    // reset-all undo still possible
    public bool ResetUndoAvailable { get; init; }

    public RoomSettings Room { get; init; } = RoomSettings.Default;
    public RoomStatus RoomStatus { get; init; } = RoomStatus.Empty;

    public static readonly AppState Empty = new(
        Array.Empty<OverlayView>(), Array.Empty<MonitorInfo>(),
        new VrStatus(VrConnection.Disconnected, null, false, 0),
        false, false, "midnight");
}

public sealed record WindowInfo(
    string Id,
    string Title,
    string Process,
    int Width,
    int Height,
    bool Minimized);

public sealed record ControllerStatus(bool Left, bool Right);

// anchor-relative pose, degrees
public sealed record OverlayPlacement(
    HandPreset Preset,
    System.Numerics.Vector3 Position,
    System.Numerics.Vector3 RotationDeg,
    bool WristTurnOnly,
    float WristAngleDeg)
{
    public static readonly OverlayPlacement Default = new(HandPreset.Custom, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, true, 45f);
}

// DoubleClick: stick double click shows lasers; Always: laser when pointing at a window
public enum LaserMode { DoubleClick, Always }

public enum PointerPose { Tip, Raw, Aim }

public sealed record InputOptions(
    bool BlockGameWhenPointing,
    bool GiveFocus,
    bool ReturnCursor,
    bool LongPressRightClick,
    bool KeepUpright,
    bool Haptics,
    LaserMode LaserMode = LaserMode.Always,
    PointerPose PointerPose = PointerPose.Tip,
    float PointerPitchDeg = 0f,
    float PointerYawDeg = 0f,
    // ignore hand tracking, controllers only
    bool ControllersOnly = true,
    bool ElevatedOnStart = false,
    // new interactions only in view
    bool GazeOnly = false,
    float GazeConeDeg = 60f,
    // bound action drags playspace
    bool SpaceDrag = false)
{
    public static readonly InputOptions Default = new(true, true, true, true, true, true);
}

public sealed record InputStatus(
    bool InteractMode,
    string? HoveredOverlayId,
    string? GrabbedOverlayId,
    bool BlockingGame,
    InputOptions Options)
{
    public static readonly InputStatus Default = new(false, null, null, false, InputOptions.Default);
}
