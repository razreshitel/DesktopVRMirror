using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Watch;

// placeholder, frontend replaces
public sealed class WatchUi : IUiFrontend
{
    public void Setup(UiSurfaceKind kind) => ImGui.StyleColorsDark();

    public void Draw(UiFrame f)
    {
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        ImGui.Begin("##watch", ImGuiWindowFlags.NoDecoration);
        var s = f.Backend.State;
        ImGui.PushFont(ImGui.GetFont(), 48f);
        ImGui.Text(DateTime.Now.ToString("HH:mm"));
        ImGui.PopFont();
        ImGui.Text($"FPS {s.Stats.AppFps:0} / {s.Stats.DisplayHz:0}, reproj {s.Stats.ReprojectionPct:0}%");
        if (ImGui.Button("Lock all")) f.Backend.Actions.Invoke(ActionIds.ToggleAllLocked);
        ImGui.End();
    }
}
