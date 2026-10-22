using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Keyboard;

// placeholder, frontend replaces
public sealed class KeyboardUi : IUiFrontend
{
    static readonly string[][] Rows =
    {
        new[] { "KeyQ", "KeyW", "KeyE", "KeyR", "KeyT", "KeyY", "KeyU", "KeyI", "KeyO", "KeyP", "Backspace" },
        new[] { "KeyA", "KeyS", "KeyD", "KeyF", "KeyG", "KeyH", "KeyJ", "KeyK", "KeyL", "Enter" },
        new[] { "KeyZ", "KeyX", "KeyC", "KeyV", "KeyB", "KeyN", "KeyM", "Space" },
    };

    public void Setup(UiSurfaceKind kind) => ImGui.StyleColorsDark();

    public void Draw(UiFrame f)
    {
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        ImGui.Begin("##kb", ImGuiWindowFlags.NoDecoration);
        var size = new Vector2(f.Width / 12f, f.Height / 3.6f);
        foreach (var row in Rows)
        {
            foreach (var code in row)
            {
                var label = code.StartsWith("Key") ? code[3..].ToLowerInvariant() : code;
                ImGui.Button(label, size);
                if (ImGui.IsItemActivated()) f.Backend.Key(code, true);
                if (ImGui.IsItemDeactivated()) f.Backend.Key(code, false);
                ImGui.SameLine();
            }
            ImGui.NewLine();
        }
        ImGui.End();
    }
}
