using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// shared controls, token colors only
public static class Widgets
{
    public static uint U32(Vector4 c) => ImGuiTheme.U32(c);

    public static void Heading(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Bold, c.M.HeadingSize);
        ImGui.TextUnformatted(text);
        ImGui.PopFont();
    }

    public static void Bold(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
        ImGui.TextUnformatted(text);
        ImGui.PopFont();
    }

    public static void Muted(UiContext c, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, c.T.TextMuted);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    public static void Small(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        ImGui.PushStyleColor(ImGuiCol.Text, c.T.TextMuted);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.PopFont();
    }

    public static void MutedWrapped(UiContext c, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, c.T.TextMuted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    public static void Colored(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    // muted uppercase-like section label
    public static void Section(UiContext c, string text)
    {
        ImGui.Dummy(new Vector2(0, c.M.Gap * 0.5f));
        ImGui.PushFont(c.Fonts.Bold, c.M.SmallSize);
        ImGui.PushStyleColor(ImGuiCol.Text, c.T.TextMuted);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.PopFont();
    }

    public static void Space(UiContext c, float mul = 1f) => ImGui.Dummy(new Vector2(0, c.M.Gap * mul));

    // finish overlapped row at pos
    public static void EndOverlap(Vector2 next)
    {
        var sp = ImGui.GetStyle().ItemSpacing.Y;
        ImGui.SetCursorScreenPos(new Vector2(next.X, next.Y - sp));
        ImGui.Dummy(Vector2.Zero);
    }

    // rounded panel, auto height
    public static bool BeginPanel(UiContext c, string id, float width = 0, float height = 0)
    {
        var flags = ImGuiChildFlags.Borders | ImGuiChildFlags.AlwaysUseWindowPadding;
        if (height <= 0) flags |= ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(c.M.Pad, c.M.Pad));
        var open = ImGui.BeginChild(id, new Vector2(width, height), flags, ImGuiWindowFlags.None);
        ImGui.PopStyleVar();
        return open;
    }

    public static void EndPanel() => ImGui.EndChild();

    // tinted full-width strip
    public static void Banner(UiContext c, Vector4 tint, string title, string? detail = null)
    {
        var bg = UiTheme.Mix(c.T.Panel, tint, 0.22f);
        var border = UiTheme.Mix(c.T.PanelBorder, tint, 0.6f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, bg);
        ImGui.PushStyleColor(ImGuiCol.Border, border);
        if (BeginPanel(c, "##banner_" + title))
        {
            var dl = ImGui.GetWindowDrawList();
            var p = ImGui.GetCursorScreenPos();
            var r = c.M.FontSize * 0.28f;
            dl.AddCircleFilled(new Vector2(p.X + r, p.Y + c.M.FontSize * 0.55f), r, U32(tint));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + r * 2 + c.M.Gap);
            Bold(c, title);
            if (!string.IsNullOrEmpty(detail))
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + r * 2 + c.M.Gap);
                MutedWrapped(c, detail);
            }
        }
        EndPanel();
        ImGui.PopStyleColor(2);
    }

    // switch, returns true when toggled
    public static bool Toggle(UiContext c, string id, ref bool value, bool enabled = true)
    {
        var size = new Vector2(c.M.ToggleW, c.M.ToggleH);
        var pos = ImGui.GetCursorScreenPos();
        if (!enabled) ImGui.BeginDisabled();
        var clicked = ImGui.InvisibleButton(id, size);
        if (!enabled) ImGui.EndDisabled();
        if (clicked) value = !value;
        var hovered = enabled && ImGui.IsItemHovered();
        var t = c.T;
        var dl = ImGui.GetWindowDrawList();
        var r = size.Y / 2f;
        var off = UiTheme.Mix(t.PanelBorder, t.Text, hovered ? 0.18f : 0.04f);
        var on = hovered ? UiTheme.Mix(t.Accent, t.AccentText, 0.12f) : t.Accent;
        var track = value ? on : off;
        if (!enabled) track = UiTheme.WithAlpha(track, 0.5f);
        dl.AddRectFilled(pos, pos + size, U32(track), r);
        var inset = MathF.Max(2f, size.Y * 0.12f);
        var kx = value ? pos.X + size.X - r : pos.X + r;
        var knob = value ? t.AccentText : t.Text;
        if (!enabled) knob = UiTheme.WithAlpha(knob, 0.5f);
        dl.AddCircleFilled(new Vector2(kx, pos.Y + r), r - inset, U32(knob));
        return clicked;
    }

    // label left, switch right
    public static bool ToggleRow(UiContext c, string id, string label, ref bool value, string? sub = null, bool enabled = true)
    {
        var start = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var rowH = MathF.Max(c.M.RowH, c.M.ToggleH + c.M.Gap);
        var textH = c.M.FontSize + (sub == null ? 0 : c.M.SmallSize + 2);
        var textY = start.Y + (rowH - textH) / 2f;

        ImGui.SetCursorScreenPos(new Vector2(start.X, textY));
        if (enabled) ImGui.TextUnformatted(label);
        else Muted(c, label);
        if (sub != null)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X, textY + c.M.FontSize + 2));
            Small(c, sub);
        }
        ImGui.SetCursorScreenPos(new Vector2(start.X + avail - c.M.ToggleW, start.Y + (rowH - c.M.ToggleH) / 2f));
        var changed = Toggle(c, id, ref value, enabled);
        EndOverlap(new Vector2(start.X, start.Y + rowH));
        return changed;
    }

    // label column, slider rest
    public static bool SliderRow(UiContext c, string id, string label, ref float v, float min, float max, string format, float labelW = 0)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        if (labelW <= 0) labelW = c.IsDashboard ? 200 : 150;
        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
        ImGui.TextUnformatted(label);
        ImGui.SameLine(labelW);
        ImGui.SetCursorPosY(y);
        ImGui.SetNextItemWidth(avail - labelW);
        var changed = ImGui.SliderFloat(id, ref v, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        return changed;
    }

    public static void Dot(UiContext c, Vector4 color)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var r = c.M.FontSize * 0.28f;
        var cy = p.Y + c.M.FontSize * 0.55f;
        dl.AddCircleFilled(new Vector2(p.X + r, cy), r, U32(color));
        ImGui.Dummy(new Vector2(r * 2, c.M.FontSize));
        ImGui.SameLine(0, c.M.Gap * 0.75f);
    }

    // "key: value" line
    public static void KeyValue(UiContext c, string key, string value, Vector4? valueColor = null, float keyW = 0)
    {
        var w = keyW > 0 ? keyW : ImGui.GetContentRegionAvail().X * 0.4f;
        Muted(c, key);
        ImGui.SameLine(w);
        if (valueColor.HasValue) Colored(valueColor.Value, value);
        else ImGui.TextUnformatted(value);
    }

    public static bool BigButton(UiContext c, string label, float width = 0, bool accent = false)
    {
        if (accent)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, c.T.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, UiTheme.Mix(c.T.Accent, c.T.AccentText, 0.15f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, UiTheme.Mix(c.T.Accent, c.T.Bg, 0.2f));
            ImGui.PushStyleColor(ImGuiCol.Text, c.T.AccentText);
        }
        var r = ImGui.Button(label, new Vector2(width, c.M.RowH * 0.85f));
        if (accent) ImGui.PopStyleColor(4);
        return r;
    }

    // soft rounded pill
    public static void Badge(UiContext c, string text, Vector4 color)
    {
        ImGui.PushFont(c.Fonts.Bold, c.M.SmallSize);
        var size = ImGui.CalcTextSize(text);
        var padX = c.M.Gap * 0.8f;
        var padY = c.M.Gap * 0.25f;
        var p = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var box = new Vector2(size.X + padX * 2, size.Y + padY * 2);
        dl.AddRectFilled(p, p + box, U32(UiTheme.Mix(c.T.Panel, color, 0.3f)), box.Y / 2f);
        dl.AddText(new Vector2(p.X + padX, p.Y + padY), U32(color), text);
        ImGui.Dummy(box);
        ImGui.PopFont();
    }
}
