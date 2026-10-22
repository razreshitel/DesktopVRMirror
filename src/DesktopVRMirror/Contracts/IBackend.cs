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
    bool? ClickThrough = null);

public static class Limits
{
    public const float WidthMin = 0.1f, WidthMax = 5f;
    public const float AlphaMin = 0.05f, AlphaMax = 1f;
    public const float CurvatureMin = 0f, CurvatureMax = 1f;
}

public interface IBackend
{
    AppState State { get; }
    ActionRegistry Actions { get; }

    // creates or removes the monitor overlay
    void SetMonitorEnabled(string monitorId, bool enabled);
    void UpdateOverlay(OverlayPatch patch);
    void SetTheme(string themeId);
}
