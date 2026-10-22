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

    public static readonly AppState Empty = new(
        Array.Empty<OverlayView>(), Array.Empty<MonitorInfo>(),
        new VrStatus(VrConnection.Disconnected, null, false, 0),
        false, false, "graphite");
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
