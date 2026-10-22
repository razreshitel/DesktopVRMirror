using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// monitors and windows not yet in VR
public sealed class AddPage
{
    public void Draw(UiContext c, Action<SourceKind, string> onAdded)
    {
        var s = c.State;
        Widgets.Heading(c, "Добавить");
        Widgets.Small(c, "Монитор или окно появится перед вами в VR");
        Widgets.Space(c, 0.5f);

        if (!Widgets.BeginPanel(c, "##addpanel", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }

        var btnW = c.IsDashboard ? 150f : 110f;
        var rowH = Widgets.RowHeight(c);
        var monitors = s.Monitors.Where(m => s.Overlays.All(o => o.Source != SourceKind.Monitor || o.SourceId != m.Id)).ToList();
        var windows = s.Windows.Where(w => s.Overlays.All(o => o.Source != SourceKind.Window || o.SourceId != w.Id)).ToList();

        Widgets.SectionLabel(c, "МОНИТОРЫ");
        if (s.Monitors.Count == 0) Widgets.MutedWrapped(c, "Мониторы не найдены. Проверьте подключение дисплея.");
        else if (monitors.Count == 0) Widgets.Small(c, "Все мониторы уже в VR");
        else
        {
            Widgets.Space(c, 0.25f);
            foreach (var m in monitors)
            {
                ImGui.PushID(m.Id);
                var avail = ImGui.GetContentRegionAvail().X;
                Widgets.RowBegin(c, false, false, rowH, out var start, out var after);
                Widgets.RowText(c, start, rowH, avail - btnW - c.M.Gap * 3, m.Name, true, $"{m.Width} x {m.Height}", null, m.Primary ? "основной" : null);
                ImGui.SetCursorScreenPos(new Vector2(start.X + avail - btnW - c.M.Gap, start.Y + (rowH - c.M.RowH * 0.85f) / 2f));
                if (Widgets.BigButton(c, "Добавить", btnW))
                {
                    c.Backend.SetMonitorEnabled(m.Id, true);
                    onAdded(SourceKind.Monitor, m.Id);
                }
                Widgets.EndOverlap(after);
                ImGui.PopID();
            }
        }

        Widgets.Section(c, "ОКНА");
        if (s.Windows.Count == 0) Widgets.MutedWrapped(c, "Нет открытых окон с заголовком.");
        else if (windows.Count == 0) Widgets.Small(c, "Все окна уже в VR");
        else
        {
            Widgets.Space(c, 0.25f);
            foreach (var w in windows)
            {
                ImGui.PushID(w.Id);
                var avail = ImGui.GetContentRegionAvail().X;
                Widgets.RowBegin(c, false, false, rowH, out var start, out var after);
                Widgets.RowText(c, start, rowH, avail - btnW - c.M.Gap * 3, w.Title, true, $"{w.Process}, {w.Width} x {w.Height}", null,
                    w.Minimized ? "свёрнуто" : null, c.T.Warn);
                ImGui.SetCursorScreenPos(new Vector2(start.X + avail - btnW - c.M.Gap, start.Y + (rowH - c.M.RowH * 0.85f) / 2f));
                if (Widgets.BigButton(c, "Добавить", btnW))
                {
                    c.Backend.AddWindow(w.Id);
                    onAdded(SourceKind.Window, w.Id);
                }
                Widgets.EndOverlap(after);
                ImGui.PopID();
            }
        }
        Widgets.EndPanel();
    }
}
