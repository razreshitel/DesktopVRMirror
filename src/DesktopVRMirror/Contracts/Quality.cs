namespace DesktopVRMirror.Contracts;

// CaptureFps 0 = display refresh rate
public sealed record QualitySettings(
    int CaptureFps,
    bool Mipmaps,
    bool PauseHidden)
{
    public static readonly QualitySettings Default = new(0, true, true);
}
