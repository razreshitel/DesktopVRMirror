using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;

namespace DesktopVRMirror.Ui;

// per-frame state for pages
public sealed class UiContext
{
    public UiFrame Frame { get; }
    public UiMetrics M { get; }
    public UiFonts Fonts { get; }
    public UiTheme T { get; }

    public IBackend Backend => Frame.Backend;
    public AppState State { get; }
    public bool IsDashboard => Frame.Kind == UiSurfaceKind.Dashboard;

    public UiContext(UiFrame frame, UiMetrics m, UiFonts fonts, UiTheme t)
    {
        Frame = frame;
        M = m;
        Fonts = fonts;
        T = t;
        State = frame.Backend.State;
    }
}
