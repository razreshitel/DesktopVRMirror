using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// placeholder, frontend replaces
public sealed class SettingsUi : IUiFrontend
{
    public void Setup(UiSurfaceKind kind) => ImGui.StyleColorsDark();

    public void Draw(UiFrame f)
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, 0));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(f.Width, f.Height));
        ImGui.Begin("DesktopVRMirror", ImGuiWindowFlags.NoDecoration);
        var s = f.Backend.State;
        ImGui.Text($"{f.Kind}: SteamVR {s.Vr.Connection}");
        foreach (var m in s.Monitors)
        {
            var on = s.Overlays.Any(o => o.SourceId == m.Id);
            if (ImGui.Checkbox($"{m.Name} {m.Width}x{m.Height}", ref on)) f.Backend.SetMonitorEnabled(m.Id, on);
        }
        foreach (var o in s.Overlays)
        {
            var w = o.WidthMeters;
            if (ImGui.SliderFloat($"Width##{o.Id}", ref w, Limits.WidthMin, Limits.WidthMax)) f.Backend.UpdateOverlay(new OverlayPatch(o.Id, WidthMeters: w));
            var a = o.Alpha;
            if (ImGui.SliderFloat($"Alpha##{o.Id}", ref a, Limits.AlphaMin, Limits.AlphaMax)) f.Backend.UpdateOverlay(new OverlayPatch(o.Id, Alpha: a));
            var c = o.Curvature;
            if (ImGui.SliderFloat($"Curvature##{o.Id}", ref c, Limits.CurvatureMin, Limits.CurvatureMax)) f.Backend.UpdateOverlay(new OverlayPatch(o.Id, Curvature: c));
        }
        ImGui.End();
    }
}
