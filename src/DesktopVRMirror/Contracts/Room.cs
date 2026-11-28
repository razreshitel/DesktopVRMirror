namespace DesktopVRMirror.Contracts;

public enum RoomVisibility { Always, Near, Off }

// boundary look, Color 0xRRGGBB
public sealed record RoomSettings(
    RoomVisibility Visibility,
    float NearDistance,
    uint Color,
    float Opacity,
    bool Walls,
    float Height)
{
    public static readonly RoomSettings Default = new(RoomVisibility.Always, 0.6f, 0xFFFFFF, 0.45f, false, 2f);
}

public enum RoomTool { None, Floor, Draw }

// heights in m from the SteamVR floor
public sealed record RoomStatus(
    RoomTool Tool,
    float? Floor,
    float? Measured,
    int Strokes,
    float AreaM2,
    int Segments)
{
    public bool CanUndo { get; init; }

    public static readonly RoomStatus Empty = new(RoomTool.None, null, null, 0, 0, 0);
}
