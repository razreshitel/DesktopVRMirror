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

    // user interface scale
    public UiMetrics Scaled(float k) => MathF.Abs(k - 1f) < 0.001f ? this : new UiMetrics
    {
        FontSize = MathF.Round(FontSize * k),
        HeadingSize = MathF.Round(HeadingSize * k),
        SmallSize = MathF.Round(SmallSize * k),
        Pad = MathF.Round(Pad * k),
        Gap = MathF.Round(Gap * k),
        RowH = MathF.Round(RowH * k),
        NavW = MathF.Round(NavW * k),
        ToggleW = MathF.Round(ToggleW * k),
        ToggleH = MathF.Round(ToggleH * k),
        GrabMinSize = MathF.Round(GrabMinSize * k),
        ScrollbarSize = MathF.Round(ScrollbarSize * k),
        FramePadding = FramePadding * k,
        ItemSpacing = ItemSpacing * k,
    };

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
