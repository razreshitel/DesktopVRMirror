using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// capture rate, mipmaps, pausing
public sealed class QualityPage
{
    static readonly int[] Rates = { 0, 30, 45, 60, 90, 120 };

    public void Draw(UiContext c)
    {
        var q = c.State.Quality;
        Widgets.Heading(c, "Качество");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.56f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##qleft", leftW, avail.Y);
        DrawSettings(c, q);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##qright", rightW, avail.Y);
        DrawOverlays(c, q);
        Widgets.EndColumn();
    }

    static void Set(UiContext c, QualitySettings q) => c.Backend.SetQuality(q);

    static void Hint(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, text);
        ImGui.PopFont();
    }

    static void DrawSettings(UiContext c, QualitySettings q)
    {
        var hz = c.State.Vr.DisplayHz;
        if (Widgets.BeginPanel(c, "##qrate"))
        {
            Widgets.SectionLabel(c, "ЧАСТОТА ЗАХВАТА");
            var names = Rates.Select(r => r == 0 ? (hz > 0 ? $"Шлем, {hz:0} Гц" : "Как у шлема") : r.ToString()).ToArray();
            var idx = Array.IndexOf(Rates, q.CaptureFps);
            var pick = Widgets.Segmented(c, "rate", names, idx, 0, 3);
            if (pick >= 0) Set(c, q with { CaptureFps = Rates[pick] });
            if (idx < 0) Widgets.Small(c, $"Сейчас: {q.CaptureFps} FPS");
            Hint(c, "«Шлем»: как у шлема. Ниже частота: меньше нагрузка на видеокарту, картинка окон обновляется реже.");
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##qflags"))
        {
            Widgets.SectionLabel(c, "ЗАХВАТ");
            var rowH = c.M.RowH * 0.85f;
            var mip = q.Mipmaps;
            if (Widgets.ToggleRow(c, "##mip", "Мип-карты", ref mip, null, true, 0, rowH)) Set(c, q with { Mipmaps = mip });
            Hint(c, "Мелкий текст на расстоянии не рябит. Небольшая нагрузка при каждом кадре захвата.");
            Widgets.Space(c, 0.5f);
            var pause = q.PauseHidden;
            if (Widgets.ToggleRow(c, "##pause", "Не захватывать невидимые окна", ref pause, null, true, 0, rowH)) Set(c, q with { PauseHidden = pause });
            Hint(c, "Скрытые окна, окна на руке, когда рука отвёрнута, и режим «Скрыть все» не тратят видеокарту.");
            Widgets.Space(c, 0.5f);
            var cursor = q.ShowCursor;
            if (Widgets.ToggleRow(c, "##cursor", "Показывать курсор мыши на окнах", ref cursor, null, true, 0, rowH)) Set(c, q with { ShowCursor = cursor });
            Hint(c, "Для всех окон и мониторов сразу.");
        }
        Widgets.EndPanel();
    }

    static void DrawOverlays(UiContext c, QualitySettings q)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##qoverlays", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ЗАХВАТ СЕЙЧАС");
        var target = q.CaptureFps > 0 ? q.CaptureFps : (int)MathF.Round(s.Vr.DisplayHz);
        Widgets.Small(c, target > 0 ? $"Цель: {target} FPS" : "Цель: частота шлема");
        Widgets.Space(c, 0.5f);
        if (s.Overlays.Count == 0) Widgets.MutedWrapped(c, "В VR пока ничего нет.");
        var keyW = ImGui.GetContentRegionAvail().X - (c.IsDashboard ? 170f : 130f);
        foreach (var o in s.Overlays)
        {
            ImGui.PushID(o.Id);
            var paused = o.CaptureFps <= 0;
            var title = Widgets.Ellipsis(o.Title, keyW - c.M.Gap);
            if (paused) Widgets.Muted(c, title);
            else ImGui.TextUnformatted(title);
            ImGui.SameLine(ImGui.GetCursorPosX() + keyW);
            var value = paused ? "пауза" : $"{o.CaptureFps:0} FPS";
            var col = paused ? c.T.TextMuted : target > 0 && o.CaptureFps < target * 0.8f ? c.T.Warn : c.T.Good;
            Widgets.Colored(col, value);
            var state = o.Hidden ? "скрыт" : !o.Visible ? "не виден" : !o.SourceAvailable ? "источник недоступен" : null;
            if (state != null)
            {
                ImGui.SameLine(0, c.M.Gap * 0.75f);
                Widgets.Small(c, state);
            }
            ImGui.PopID();
        }
        Widgets.EndPanel();
    }
}
