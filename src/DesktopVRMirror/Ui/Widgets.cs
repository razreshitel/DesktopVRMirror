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
        SectionLabel(c, text);
    }

    public static void SectionLabel(UiContext c, string text)
    {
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

    // plain scroll area, no background
    public static void BeginColumn(UiContext c, string id, float width, float height)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, UiTheme.WithAlpha(c.T.Bg, 0f));
        ImGui.BeginChild(id, new Vector2(width, height), ImGuiChildFlags.None, ImGuiWindowFlags.None);
        ImGui.PopStyleColor();
    }

    public static void EndColumn() => ImGui.EndChild();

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
    public static bool ToggleRow(UiContext c, string id, string label, ref bool value, string? sub = null, bool enabled = true, float width = 0, float rowH = 0)
    {
        var start = ImGui.GetCursorScreenPos();
        var avail = width > 0 ? width : ImGui.GetContentRegionAvail().X;
        if (rowH <= 0) rowH = c.M.RowH;
        rowH = MathF.Max(rowH, c.M.ToggleH + c.M.Gap);
        label = Ellipsis(label, avail - c.M.ToggleW - c.M.Gap);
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
        var x = ImGui.GetCursorPosX();
        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
        ImGui.TextUnformatted(label);
        ImGui.SetCursorPos(new Vector2(x + labelW, y));
        ImGui.SetNextItemWidth(avail - labelW);
        var changed = ImGui.SliderFloat(id, ref v, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        return changed;
    }

    // list rows

    public static float RowHeight(UiContext c) => c.M.RowH + c.M.SmallSize + c.M.Gap * 0.5f;

    // selectable row background
    public static bool RowBegin(UiContext c, bool selected, bool selectable, float rowH, out Vector2 start, out Vector2 after)
    {
        start = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var clicked = false;
        if (selectable)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, c.T.Rounding * 0.75f);
            clicked = ImGui.Selectable("##row", selected, ImGuiSelectableFlags.AllowOverlap, new Vector2(avail, rowH));
            ImGui.PopStyleVar();
        }
        else ImGui.Dummy(new Vector2(avail, rowH));
        after = ImGui.GetCursorScreenPos();
        return clicked;
    }

    // title + sub line, optional badge
    public static void RowText(UiContext c, Vector2 start, float rowH, float maxW, string title, bool strong, string sub,
        Vector4? subColor = null, string? badge = null, Vector4? badgeColor = null)
    {
        var textX = start.X + c.M.Gap;
        var textY = start.Y + (rowH - (c.M.FontSize + c.M.SmallSize + 2)) / 2f;
        var badgeW = 0f;
        if (badge != null)
        {
            ImGui.PushFont(c.Fonts.Bold, c.M.SmallSize);
            badgeW = ImGui.CalcTextSize(badge).X + c.M.Gap * 2.4f;
            ImGui.PopFont();
        }
        ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
        var t = Ellipsis(title, maxW - badgeW);
        ImGui.PopFont();
        ImGui.SetCursorScreenPos(new Vector2(textX, textY));
        if (strong) Bold(c, t);
        else Muted(c, t);
        if (badge != null)
        {
            ImGui.SameLine(0, c.M.Gap * 0.75f);
            Badge(c, badge, badgeColor ?? c.T.Accent);
        }
        ImGui.SetCursorScreenPos(new Vector2(textX, textY + c.M.FontSize + 2));
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        var subT = Ellipsis(sub, maxW);
        if (subColor.HasValue) Colored(subColor.Value, subT);
        else Muted(c, subT);
        ImGui.PopFont();
    }

    // "-" or "+" button, glyph drawn centered
    public static bool StepButton(UiContext c, string id, Vector2 size, bool plus, bool enabled = true)
    {
        if (!enabled) ImGui.BeginDisabled();
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Button(id, size);
        if (!enabled) ImGui.EndDisabled();
        var dl = ImGui.GetWindowDrawList();
        var center = pos + size / 2f;
        var half = MathF.Round(MathF.Min(size.X, size.Y) * 0.22f);
        var th = MathF.Max(2f, MathF.Round(c.M.FontSize * 0.1f));
        var col = U32(enabled ? c.T.Text : c.T.TextMuted);
        dl.AddRectFilled(new Vector2(center.X - half, center.Y - th / 2f), new Vector2(center.X + half, center.Y + th / 2f), col);
        if (plus) dl.AddRectFilled(new Vector2(center.X - th / 2f, center.Y - half), new Vector2(center.X + th / 2f, center.Y + half), col);
        return clicked;
    }

    // label, "-" slider "+", fine step
    public static bool StepSliderRow(UiContext c, string id, string label, ref float v, float min, float max, float step, string format, float labelW = 0)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        if (labelW <= 0) labelW = c.IsDashboard ? 200 : 150;
        var fp = ImGui.GetStyle().FramePadding;
        var h = c.M.FontSize + fp.Y * 2;
        var btnW = MathF.Round(h * 1.4f);
        var gap = c.M.Gap * 0.5f;
        var x = ImGui.GetCursorPosX();
        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vector2(x, y + fp.Y));
        ImGui.TextUnformatted(label);
        ImGui.PushID(id);
        var changed = false;
        ImGui.SetCursorPos(new Vector2(x + labelW, y));
        if (StepButton(c, "##minus", new Vector2(btnW, h), false))
        {
            v = MathF.Max(min, v - step);
            changed = true;
        }
        ImGui.SetCursorPos(new Vector2(x + labelW + btnW + gap, y));
        ImGui.SetNextItemWidth(avail - labelW - (btnW + gap) * 2);
        changed |= ImGui.SliderFloat("##s", ref v, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        ImGui.SetCursorPos(new Vector2(x + avail - btnW, y));
        if (StepButton(c, "##plus", new Vector2(btnW, h), true))
        {
            v = MathF.Min(max, v + step);
            changed = true;
        }
        ImGui.PopID();
        if (changed) v = MathF.Round(v / step) * step;
        return changed;
    }

    // "-" value "+", returns -1, 0, +1; width out
    public static int IntStepper(UiContext c, string id, int value, int min, int max, float btn, out float width)
    {
        var gap = c.M.Gap * 0.5f;
        var x = ImGui.GetCursorPosX();
        var y = ImGui.GetCursorPosY();
        ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
        var numW = MathF.Max(ImGui.CalcTextSize("88").X, ImGui.CalcTextSize(value.ToString()).X);
        var tw = ImGui.CalcTextSize(value.ToString()).X;
        ImGui.PopFont();
        var delta = 0;
        ImGui.PushID(id);
        ImGui.SetCursorPos(new Vector2(x, y));
        if (StepButton(c, "##minus", new Vector2(btn, btn), false, value > min)) delta = -1;
        ImGui.SetCursorPos(new Vector2(x + btn + gap + (numW - tw) / 2f, y + (btn - c.M.FontSize) / 2f));
        Bold(c, value.ToString());
        ImGui.SetCursorPos(new Vector2(x + btn + gap + numW + gap, y));
        if (StepButton(c, "##plus", new Vector2(btn, btn), true, value < max)) delta = 1;
        ImGui.PopID();
        width = btn * 2 + gap * 2 + numW;
        return delta;
    }

    // two label+slider columns, aligned
    public static bool SliderCell(string id, string label, ref float v, float min, float max, string format, float x, float width, float labelW)
    {
        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vector2(x, y + ImGui.GetStyle().FramePadding.Y));
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(x + labelW, y));
        ImGui.SetNextItemWidth(width - labelW);
        return ImGui.SliderFloat(id, ref v, min, max, format, ImGuiSliderFlags.AlwaysClamp);
    }

    // trims with "..." to fit
    public static string Ellipsis(string text, float maxW)
    {
        if (maxW <= 0 || ImGui.CalcTextSize(text).X <= maxW) return text;
        var n = text.Length;
        while (n > 1 && ImGui.CalcTextSize(text[..n] + "...").X > maxW) n--;
        return text[..n].TrimEnd() + "...";
    }

    // button row, one selected; returns clicked index or -1
    public static int Segmented(UiContext c, string id, IReadOnlyList<string> labels, int selected, float width = 0, int maxCols = 0)
    {
        var avail = width > 0 ? width : ImGui.GetContentRegionAvail().X;
        var gap = c.M.Gap * 0.5f;
        var padX = ImGui.GetStyle().FramePadding.X * 2;
        var need = gap * (labels.Count - 1);
        foreach (var l in labels) need += ImGui.CalcTextSize(l).X + padX;
        var cols = need <= avail ? labels.Count : Math.Max(1, (labels.Count + 1) / 2);
        if (maxCols > 0) cols = Math.Min(cols, maxCols);
        var w = (avail - gap * (cols - 1)) / cols;
        var h = c.M.RowH * 0.8f;
        var clicked = -1;
        ImGui.PushID(id);
        for (var i = 0; i < labels.Count; i++)
        {
            if (i % cols != 0) ImGui.SameLine(0, gap);
            var sel = i == selected;
            if (sel)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, c.T.Accent);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, c.T.Accent);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, c.T.Accent);
                ImGui.PushStyleColor(ImGuiCol.Text, c.T.AccentText);
            }
            ImGui.PushID(i);
            if (ImGui.Button(Ellipsis(labels[i], w - padX), new Vector2(w, h))) clicked = i;
            ImGui.PopID();
            if (sel) ImGui.PopStyleColor(4);
        }
        ImGui.PopID();
        return clicked;
    }

    // colored dot + wrapped text
    public static void Note(UiContext c, Vector4 color, string text)
    {
        Dot(c, color);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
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

    public static float ButtonHeight(UiContext c) => c.M.RowH * 0.85f;

    // input as tall as BigButton
    public static void PushFieldHeight(UiContext c) =>
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(ImGui.GetStyle().FramePadding.X, MathF.Max(0f, (ButtonHeight(c) - ImGui.GetFontSize()) / 2f)));

    public static bool BigButton(UiContext c, string label, float width = 0, bool accent = false, bool danger = false, bool enabled = true)
    {
        var tinted = accent || danger;
        if (tinted)
        {
            var tint = danger ? UiTheme.Mix(c.T.Panel, c.T.Bad, 0.35f) : c.T.Accent;
            ImGui.PushStyleColor(ImGuiCol.Button, tint);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, UiTheme.Mix(tint, c.T.AccentText, 0.15f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, UiTheme.Mix(tint, c.T.Bg, 0.2f));
            ImGui.PushStyleColor(ImGuiCol.Text, danger ? c.T.Text : c.T.AccentText);
        }
        if (!enabled) ImGui.BeginDisabled();
        var r = ImGui.Button(label, new Vector2(width, ButtonHeight(c)));
        if (!enabled) ImGui.EndDisabled();
        if (tinted) ImGui.PopStyleColor(4);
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
