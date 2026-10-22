using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// placeholder, frontend replaces
public sealed class ToastUi : IUiFrontend
{
    public void Setup(UiSurfaceKind kind) => ImGui.StyleColorsDark();

    public void Draw(UiFrame f)
    {
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        ImGui.Begin("##toasts", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground);
        foreach (var t in f.Backend.State.Toasts)
        {
            ImGui.Text(t.Title);
            ImGui.TextWrapped(t.Text);
            ImGui.Separator();
        }
        ImGui.End();
    }
}
