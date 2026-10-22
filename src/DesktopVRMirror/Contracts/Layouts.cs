namespace DesktopVRMirror.Contracts;

// saved set of overlays with their placement
public sealed record LayoutInfo(
    string Name,
    int Monitors,
    int Windows,
    DateTime SavedAt)
{
    // SteamVR app keys that load this layout on start
    public IReadOnlyList<string> AutoForApps { get; init; } = Array.Empty<string>();
}

public sealed record VrAppInfo(string AppKey, string Name);
