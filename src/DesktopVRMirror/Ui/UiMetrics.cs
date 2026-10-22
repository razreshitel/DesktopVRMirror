using System.Numerics;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Ui;

// per-surface sizes in pixels
public sealed class UiMetrics
{
    public float FontSize { get; init; }
    public float HeadingSize { get; init; }
    public float SmallSize { get; init; }
    public float Pad { get; init; }
    public float Gap { get; init; }
    public float RowH { get; init; }
    public float NavW { get; init; }
    public float ToggleW { get; init; }
    public float ToggleH { get; init; }
    public float GrabMinSize { get; init; }
    public float ScrollbarSize { get; init; }
    public Vector2 FramePadding { get; init; }
    public Vector2 ItemSpacing { get; init; }

    public static UiMetrics For(UiSurfaceKind kind) => kind == UiSurfaceKind.Dashboard ? Dashboard : Desktop;

    // laser in VR, big targets
    public static readonly UiMetrics Dashboard = new()
    {
        FontSize = 22,
        HeadingSize = 30,
        SmallSize = 17,
        Pad = 18,
        Gap = 10,
        RowH = 54,
        NavW = 260,
        ToggleW = 62,
        ToggleH = 32,
        GrabMinSize = 28,
        ScrollbarSize = 18,
        FramePadding = new Vector2(12, 9),
        ItemSpacing = new Vector2(10, 10),
    };

    public static readonly UiMetrics Desktop = new()
    {
        FontSize = 17,
        HeadingSize = 24,
        SmallSize = 14,
        Pad = 14,
        Gap = 8,
        RowH = 44,
        NavW = 220,
        ToggleW = 46,
        ToggleH = 24,
        GrabMinSize = 18,
        ScrollbarSize = 14,
        FramePadding = new Vector2(10, 6),
        ItemSpacing = new Vector2(8, 8),
    };
}
