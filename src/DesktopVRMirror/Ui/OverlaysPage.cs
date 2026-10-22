using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// monitors list + overlay settings
public sealed class OverlaysPage
{
    const float CropMax = 0.9f;
    const float CropMinSpan = 0.05f;

    string? _selected;

    public void Draw(UiContext c)
    {
        var s = c.State;
        Widgets.Heading(c, "Оверлеи");
        Widgets.Space(c, 0.5f);

        DrawGlobalToggles(c);
        Widgets.Space(c);

        if (s.Monitors.Count == 0)
        {
            if (Widgets.BeginPanel(c, "##nomon"))
            {
                Widgets.Bold(c, "Мониторы не найдены");
                Widgets.MutedWrapped(c, "Windows не сообщает ни об одном дисплее. Проверьте подключение монитора и перезапустите приложение.");
            }
            Widgets.EndPanel();
            return;
        }

        if (_selected == null || s.Monitors.All(m => m.Id != _selected))
            _selected = (s.Overlays.FirstOrDefault(o => o.Source == SourceKind.Monitor)?.SourceId) ?? s.Monitors[0].Id;

        var avail = ImGui.GetContentRegionAvail();
        var listW = MathF.Round(MathF.Max(avail.X * 0.4f, c.IsDashboard ? 380 : 300));
        var right = avail.X - listW - c.M.Gap;

        ImGui.BeginChild("##monlist", new Vector2(listW, avail.Y), ImGuiChildFlags.None, ImGuiWindowFlags.None);
        DrawMonitorList(c);
        ImGui.EndChild();

        ImGui.SameLine(0, c.M.Gap);

        ImGui.BeginChild("##ovsettings", new Vector2(right, avail.Y), ImGuiChildFlags.None, ImGuiWindowFlags.None);
        DrawSettings(c);
        ImGui.EndChild();
    }

    void DrawGlobalToggles(UiContext c)
    {
        var s = c.State;
        var avail = ImGui.GetContentRegionAvail().X;
        var half = (avail - c.M.Gap) / 2f;
        ActionToggle(c, "##lockAll", ActionIds.ToggleAllLocked, "Заблокировать все окна", "Окна нельзя двигать и масштабировать", s.AllLocked, half);
        ImGui.SameLine(0, c.M.Gap);
        ActionToggle(c, "##clickAll", ActionIds.ToggleAllClickThrough, "Клик сквозь все окна", "Лазер проходит сквозь окна в игру", s.AllClickThrough, half);
    }

    static void ActionToggle(UiContext c, string id, string actionId, string label, string sub, bool fallback, float width)
    {
        var action = c.Backend.Actions.Get(actionId);
        var on = action?.IsActive?.Invoke() ?? fallback;
        if (Widgets.BeginPanel(c, id + "panel", width))
        {
            if (Widgets.ToggleRow(c, id, label, ref on, sub, action != null)) action?.Invoke();
        }
        Widgets.EndPanel();
    }

    void DrawMonitorList(UiContext c)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##monpanel", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.Section(c, "МОНИТОРЫ");
        var enabled = s.Overlays.Count(o => o.Source == SourceKind.Monitor);
        Widgets.Small(c, enabled == 0 ? "Ни один не включён" : $"Включено: {enabled} из {s.Monitors.Count}");
        Widgets.Space(c, 0.5f);

        var rowH = c.M.RowH + c.M.SmallSize + c.M.Gap * 0.5f;
        var avail = ImGui.GetContentRegionAvail().X;
        foreach (var m in s.Monitors)
        {
            ImGui.PushID(m.Id);
            var on = s.Overlays.Any(o => o.SourceId == m.Id);
            var selected = m.Id == _selected;
            var start = ImGui.GetCursorScreenPos();

            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, c.T.Rounding * 0.75f);
            if (ImGui.Selectable("##row", selected, ImGuiSelectableFlags.AllowOverlap, new Vector2(avail, rowH)))
                _selected = m.Id;
            ImGui.PopStyleVar();
            var after = ImGui.GetCursorScreenPos();

            var textX = start.X + c.M.Gap;
            var textY = start.Y + (rowH - (c.M.FontSize + c.M.SmallSize + 2)) / 2f;
            ImGui.SetCursorScreenPos(new Vector2(textX, textY));
            if (on) Widgets.Bold(c, m.Name);
            else Widgets.Muted(c, m.Name);
            if (m.Primary)
            {
                ImGui.SameLine(0, c.M.Gap * 0.75f);
                Widgets.Badge(c, "основной", c.T.Accent);
            }
            ImGui.SetCursorScreenPos(new Vector2(textX, textY + c.M.FontSize + 2));
            Widgets.Small(c, $"{m.Width} x {m.Height}" + (on ? ", в VR" : ""));

            ImGui.SetCursorScreenPos(new Vector2(start.X + avail - c.M.ToggleW - c.M.Gap, start.Y + (rowH - c.M.ToggleH) / 2f));
            if (Widgets.Toggle(c, "##on", ref on))
            {
                c.Backend.SetMonitorEnabled(m.Id, on);
                _selected = m.Id;
            }
            Widgets.EndOverlap(after);
            ImGui.PopID();
        }
        Widgets.EndPanel();
    }

    void DrawSettings(UiContext c)
    {
        var s = c.State;
        var mon = s.Monitors.FirstOrDefault(m => m.Id == _selected);
        var ov = s.Overlays.FirstOrDefault(o => o.Source == SourceKind.Monitor && o.SourceId == _selected);

        if (!Widgets.BeginPanel(c, "##settings", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }

        if (mon == null)
        {
            Widgets.MutedWrapped(c, "Выберите монитор в списке.");
            Widgets.EndPanel();
            return;
        }

        if (ov == null)
        {
            var anyOn = s.Overlays.Any(o => o.Source == SourceKind.Monitor);
            Widgets.Bold(c, mon.Name);
            Widgets.Small(c, $"{mon.Width} x {mon.Height}");
            Widgets.Space(c);
            Widgets.MutedWrapped(c, anyOn
                ? "Этот монитор выключен. Включите его, чтобы настроить оверлей."
                : "Ни один монитор не включён, в VR пока ничего нет. Включите монитор, и он появится перед вами.");
            Widgets.Space(c);
            if (Widgets.BigButton(c, "Показать в VR", c.IsDashboard ? 320 : 240, accent: true))
                c.Backend.SetMonitorEnabled(mon.Id, true);
            Widgets.EndPanel();
            return;
        }

        Widgets.Bold(c, ov.Title);
        Widgets.Small(c, $"Источник {ov.SourceWidth} x {ov.SourceHeight}, захват {ov.CaptureFps:0} FPS" + (ov.Visible ? "" : ", скрыт"));
        Widgets.Space(c, 0.5f);

        var w = ov.WidthMeters;
        if (Widgets.SliderRow(c, "##width", "Ширина", ref w, Limits.WidthMin, Limits.WidthMax, "%.2f м"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, WidthMeters: w));

        var a = ov.Alpha * 100f;
        if (Widgets.SliderRow(c, "##alpha", "Непрозрачность", ref a, Limits.AlphaMin * 100f, Limits.AlphaMax * 100f, "%.0f %%"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Alpha: a / 100f));

        var cv = ov.Curvature * 100f;
        if (Widgets.SliderRow(c, "##curve", "Изгиб", ref cv, Limits.CurvatureMin * 100f, Limits.CurvatureMax * 100f, "%.0f %%"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Curvature: cv / 100f));

        Widgets.Section(c, "ОБРЕЗКА");
        DrawCrop(c, ov);

        Widgets.Section(c, "ЗАХВАТ");
        var cursor = ov.Cursor;
        if (Widgets.ToggleRow(c, "##cursor", "Показывать курсор", ref cursor, "Курсор мыши виден на оверлее"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Cursor: cursor));

        var locked = ov.Locked;
        if (Widgets.ToggleRow(c, "##locked", "Заблокировать", ref locked, "Нельзя двигать и масштабировать"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Locked: locked));

        var ct = ov.ClickThrough;
        if (Widgets.ToggleRow(c, "##clickthrough", "Клик сквозь", ref ct, "Лазер проходит сквозь окно в игру"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, ClickThrough: ct));

        Widgets.EndPanel();
    }

    // crop as percent from each edge
    static void DrawCrop(UiContext c, OverlayView ov)
    {
        var crop = ov.Crop;
        var left = crop.U0 * 100f;
        var top = crop.V0 * 100f;
        var right = (1f - crop.U1) * 100f;
        var bottom = (1f - crop.V1) * 100f;
        var changed = false;

        var avail = ImGui.GetContentRegionAvail().X;
        var half = (avail - c.M.Gap) / 2f;
        var labelW = c.IsDashboard ? 110f : 85f;

        var y = ImGui.GetCursorPosY();
        ImGui.BeginGroup();
        changed |= CropSlider(c, "##cl", "Слева", ref left, right, half, labelW);
        changed |= CropSlider(c, "##ct", "Сверху", ref top, bottom, half, labelW);
        ImGui.EndGroup();
        ImGui.SameLine(0, c.M.Gap);
        ImGui.SetCursorPosY(y);
        ImGui.BeginGroup();
        changed |= CropSlider(c, "##cr", "Справа", ref right, left, half, labelW);
        changed |= CropSlider(c, "##cb", "Снизу", ref bottom, top, half, labelW);
        ImGui.EndGroup();

        if (changed)
        {
            var u0 = Math.Clamp(left / 100f, 0f, 1f);
            var v0 = Math.Clamp(top / 100f, 0f, 1f);
            var u1 = Math.Clamp(1f - right / 100f, 0f, 1f);
            var v1 = Math.Clamp(1f - bottom / 100f, 0f, 1f);
            if (u1 - u0 < CropMinSpan) u1 = MathF.Min(1f, u0 + CropMinSpan);
            if (v1 - v0 < CropMinSpan) v1 = MathF.Min(1f, v0 + CropMinSpan);
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Crop: new CropRect(u0, v0, u1, v1)));
        }

        var isFull = crop == CropRect.Full;
        if (!isFull)
        {
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Сбросить обрезку", c.IsDashboard ? 300 : 220))
                c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Crop: CropRect.Full));
        }
    }

    static bool CropSlider(UiContext c, string id, string label, ref float v, float opposite, float width, float labelW)
    {
        var max = MathF.Min(CropMax * 100f, 100f - opposite - CropMinSpan * 100f);
        var y = ImGui.GetCursorPosY();
        var x = ImGui.GetCursorPosX();
        ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(x + labelW, y));
        ImGui.SetNextItemWidth(width - labelW);
        return ImGui.SliderFloat(id, ref v, 0f, MathF.Max(0f, max), "%.0f %%", ImGuiSliderFlags.AlwaysClamp);
    }
}
