using System.Numerics;

namespace DesktopVRMirror.Contracts;

public enum WatchSide { Back, Inner }

public enum WatchVisibility { Always, WristTurn, Button }

// one widget in the grid; Type is a catalog id owned by the frontend
public sealed record WatchWidget(
    string Type,
    int X, int Y, int W, int H)
{
    public Dictionary<string, string> Options { get; init; } = new();
}

public sealed record WatchPage(IReadOnlyList<WatchWidget> Widgets);

public sealed record WatchSettings(
    bool Enabled,
    AnchorKind Hand,
    WatchSide Side,
    WatchVisibility Visibility,
    bool Clickable,
    float WidthMeters,
    float Alpha,
    Vector3 Offset,
    Vector3 RotationDeg,
    int Cols,
    int Rows,
    IReadOnlyList<WatchPage> Pages)
{
    // null: app theme
    public string? ThemeId { get; init; }
    public string PresetId { get; init; } = "standard";
    public float WristAngleDeg { get; init; } = 45f;

    // false: grab and move along the arm
    public bool Locked { get; init; } = true;

    // press by touching with the other controller tip
    public bool Poke { get; init; } = true;

    public static readonly WatchSettings Default = new(true, AnchorKind.LeftHand, WatchSide.Back, WatchVisibility.WristTurn,
        true, 0.16f, 1f, Vector3.Zero, Vector3.Zero, 4, 3, Array.Empty<WatchPage>());
}

// compositor stats, averaged over 1 s
public sealed record VrStats(
    float AppFps,
    float DisplayHz,
    float GpuMs,
    float CpuMs,
    float ReprojectionPct,
    int DroppedPerSec)
{
    public static readonly VrStats Empty = new(0, 0, 0, 0, 0, 0);
}

public enum BatteryDevice { Hmd, LeftController, RightController, Tracker }

public enum BatterySource { OpenVr, PicoLog, Adb }

// Percent 0..1
public sealed record BatteryInfo(
    BatteryDevice Device,
    string Name,
    float Percent,
    bool Charging,
    BatterySource Source,
    DateTime UpdatedAt);

public sealed record NamedWatchPreset(string Name, WatchSettings Watch);

public sealed record WatchStatus(
    // watch is shown right now
    bool Visible,
    // laser of the other hand is on the watch
    bool Hovered,
    int Page);
