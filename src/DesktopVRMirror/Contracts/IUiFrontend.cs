namespace DesktopVRMirror.Contracts;

public enum UiSurfaceKind { Dashboard, Desktop, Watch, Keyboard, Toast }

public sealed record UiFrame(
    IBackend Backend,
    UiSurfaceKind Kind,
    float Width,
    float Height,
    float DeltaTime,
    double Time);

// frontend entry point, one instance per surface
public interface IUiFrontend
{
    // ImGui context is current; load fonts, style
    void Setup(UiSurfaceKind kind);

    // between ImGui.NewFrame and ImGui.Render
    void Draw(UiFrame frame);
}
