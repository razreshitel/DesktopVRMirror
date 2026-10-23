using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

public enum UiIcon { ClickThrough, Lock, Unlock, Through, Eye, EyeOff, Trash }

// compact icon + label toggles, laser-sized
public static class IconButtons
{
    // Segoe Fluent Icons / MDL2 code points
    static string Glyph(UiIcon icon) => icon switch
    {
        UiIcon.Lock => "",
        UiIcon.Unlock => "",
        UiIcon.Through => "",
        UiIcon.Eye => "",
        UiIcon.EyeOff => "",
        _ => "",
    };

    public static float Height(UiContext c) => c.M.RowH * 1.35f;

    public static float Width(UiContext c, string label)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        var w = ImGui.CalcTextSize(label).X + c.M.Gap * 2;
        ImGui.PopFont();
        return MathF.Max(c.M.RowH * 1.5f, w);
    }

    // softActive: reddish "off" state, softer than danger
    public static bool Draw(UiContext c, string id, UiIcon icon, string label, bool active, bool danger = false, bool enabled = true, bool softActive = false, string? tooltip = null)
    {
        var size = new Vector2(Width(c, label), Height(c));
        var pos = ImGui.GetCursorScreenPos();
        if (!enabled) ImGui.BeginDisabled();
        var clicked = ImGui.InvisibleButton(id, size);
        if (!enabled) ImGui.EndDisabled();
        var hovered = enabled && ImGui.IsItemHovered();
        var held = enabled && ImGui.IsItemActive();
        if (hovered && tooltip != null) ImGui.SetTooltip(tooltip);
        var t = c.T;
        var soft = active && softActive;
        var fill = danger ? UiTheme.Mix(t.Panel, t.Bad, 0.35f) : soft ? UiTheme.Mix(t.Panel, t.Bad, 0.16f) : active ? t.Accent : UiTheme.Mix(t.Panel, t.Text, 0.08f);
        if (held) fill = t.Accent;
        else if (hovered) fill = UiTheme.Mix(fill, t.Text, 0.12f);
        if (!enabled) fill = UiTheme.WithAlpha(fill, 0.5f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, Widgets.U32(fill), t.Rounding * 0.75f);
        if (soft && !held) dl.AddRect(pos, pos + size, Widgets.U32(UiTheme.Mix(t.PanelBorder, t.Bad, 0.5f)), t.Rounding * 0.75f);
        var col = held ? t.AccentText : soft ? UiTheme.Mix(t.Text, t.Bad, 0.55f) : active ? t.AccentText : t.Text;
        if (!enabled) col = t.TextMuted;

        // label at the bottom, glyph in the space above
        var labelY = pos.Y + size.Y - c.M.SmallSize - c.M.Gap * 0.5f;
        var glyphSize = MathF.Round(size.Y * 0.44f);
        var glyphTop = pos.Y + (labelY - c.M.Gap * 0.6f - pos.Y - glyphSize) / 2f;
        if (c.Fonts.HasIcons && icon != UiIcon.ClickThrough)
        {
            var g = Glyph(icon);
            ImGui.PushFont(c.Fonts.Icons, glyphSize);
            var gw = ImGui.CalcTextSize(g).X;
            dl.AddText(new Vector2(pos.X + (size.X - gw) / 2f, glyphTop), Widgets.U32(col), g);
            ImGui.PopFont();
        }
        else DrawFallback(dl, icon, new Vector2(pos.X + size.X / 2f, glyphTop + glyphSize / 2f), glyphSize * 0.45f, Widgets.U32(col));

        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        var tw = ImGui.CalcTextSize(label).X;
        dl.AddText(new Vector2(pos.X + (size.X - tw) / 2f, labelY), Widgets.U32(col), label);
        ImGui.PopFont();
        return clicked;
    }

    // no icon font: simple shapes, s = half extent
    static void DrawFallback(ImDrawListPtr dl, UiIcon icon, Vector2 cen, float s, uint col)
    {
        var th = MathF.Max(2f, s * 0.22f);
        switch (icon)
        {
            case UiIcon.ClickThrough:
                // crossed-out mouse
                var bodyMin = cen + new Vector2(-0.55f * s, -0.95f * s);
                var bodyMax = cen + new Vector2(0.55f * s, 0.95f * s);
                dl.AddRect(bodyMin, bodyMax, col, 0.55f * s, ImDrawFlags.RoundCornersAll, th);
                dl.AddLine(new Vector2(cen.X, bodyMin.Y), new Vector2(cen.X, cen.Y - 0.15f * s), col, th);
                dl.AddLine(new Vector2(bodyMin.X, cen.Y - 0.15f * s), new Vector2(bodyMax.X, cen.Y - 0.15f * s), col, th);
                dl.AddLine(cen + new Vector2(-1.05f * s, 1.05f * s), cen + new Vector2(1.05f * s, -1.05f * s), col, th * 1.3f);
                break;
            case UiIcon.Lock:
            case UiIcon.Unlock:
                dl.AddRectFilled(cen + new Vector2(-0.65f * s, -0.05f * s), cen + new Vector2(0.65f * s, 0.95f * s), col, s * 0.15f);
                dl.PathArcTo(cen + new Vector2(icon == UiIcon.Unlock ? 0.3f * s : 0, -0.1f * s), 0.42f * s, MathF.PI, MathF.PI * 2f, 12);
                dl.PathStroke(col, ImDrawFlags.None, th);
                break;
            case UiIcon.Through:
                dl.AddRect(cen + new Vector2(-0.8f * s, -0.4f * s), cen + new Vector2(0.4f * s, 0.8f * s), col, 0, ImDrawFlags.None, th);
                dl.AddRect(cen + new Vector2(-0.4f * s, -0.8f * s), cen + new Vector2(0.8f * s, 0.4f * s), col, 0, ImDrawFlags.None, th);
                break;
            case UiIcon.Eye:
            case UiIcon.EyeOff:
                dl.AddCircle(cen, 0.8f * s, col, 16, th);
                dl.AddCircleFilled(cen, 0.3f * s, col);
                if (icon == UiIcon.EyeOff) dl.AddLine(cen + new Vector2(-0.9f * s, 0.9f * s), cen + new Vector2(0.9f * s, -0.9f * s), col, th);
                break;
            default:
                dl.AddRect(cen + new Vector2(-0.55f * s, -0.5f * s), cen + new Vector2(0.55f * s, 0.9f * s), col, 0, ImDrawFlags.None, th);
                dl.AddLine(cen + new Vector2(-0.75f * s, -0.5f * s), cen + new Vector2(0.75f * s, -0.5f * s), col, th);
                break;
        }
    }

    // UAC-style shield: accent and warn quarters
    public static void DrawShield(ImDrawListPtr dl, UiContext c, Vector2 cen, float s, uint outline)
    {
        var a = Widgets.U32(c.T.Accent);
        var w = Widgets.U32(c.T.Warn);
        var tl = cen + new Vector2(-0.8f * s, -0.9f * s);
        var tr = cen + new Vector2(0.8f * s, -0.9f * s);
        var ml = cen + new Vector2(-0.8f * s, 0.15f * s);
        var mr = cen + new Vector2(0.8f * s, 0.15f * s);
        var bot = cen + new Vector2(0, 0.95f * s);
        var top = cen + new Vector2(0, -0.9f * s);
        var mid = cen + new Vector2(0, 0.15f * s);
        var lm = cen + new Vector2(-0.8f * s, -0.37f * s);
        var rm = cen + new Vector2(0.8f * s, -0.37f * s);
        var cm = cen + new Vector2(0, -0.37f * s);
        dl.AddQuadFilled(tl, top, cm, lm, a);
        dl.AddQuadFilled(top, tr, rm, cm, w);
        dl.AddQuadFilled(lm, cm, mid, ml, w);
        dl.AddQuadFilled(cm, rm, mr, mid, a);
        dl.AddTriangleFilled(ml, mid, bot, a);
        dl.AddTriangleFilled(mid, mr, bot, w);
        dl.PathLineTo(tl);
        dl.PathLineTo(tr);
        dl.PathLineTo(mr);
        dl.PathLineTo(bot);
        dl.PathLineTo(ml);
        dl.PathStroke(outline, ImDrawFlags.Closed, MathF.Max(1.5f, s * 0.12f));
    }

    // header button with the admin shield
    public static bool ShieldButton(UiContext c, string id, string label, float width, bool active, bool error, string? tooltip, bool pending = false)
    {
        var h = c.M.RowH * 0.85f;
        var size = new Vector2(width, h);
        var pos = ImGui.GetCursorScreenPos();
        if (pending) ImGui.BeginDisabled();
        var clicked = ImGui.InvisibleButton(id, size);
        if (pending) ImGui.EndDisabled();
        var hovered = !pending && ImGui.IsItemHovered();
        var held = !pending && ImGui.IsItemActive();
        if (hovered && tooltip != null) ImGui.SetTooltip(tooltip);
        var t = c.T;
        var fill = active ? UiTheme.Mix(t.Panel, t.Good, 0.28f) : UiTheme.Mix(t.Panel, t.Text, pending ? 0.04f : 0.08f);
        if (held) fill = UiTheme.Mix(fill, t.Bg, 0.2f);
        else if (hovered) fill = UiTheme.Mix(fill, t.Text, 0.12f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, Widgets.U32(fill), t.Rounding);
        if (active) dl.AddRect(pos, pos + size, Widgets.U32(UiTheme.Mix(t.PanelBorder, t.Good, 0.6f)), t.Rounding);
        else if (error) dl.AddRect(pos, pos + size, Widgets.U32(UiTheme.Mix(t.PanelBorder, t.Bad, 0.7f)), t.Rounding);
        else if (pending) dl.AddRect(pos, pos + size, Widgets.U32(UiTheme.Mix(t.PanelBorder, t.Warn, 0.5f)), t.Rounding);
        var s = h * 0.3f;
        var cen = new Vector2(pos.X + c.M.Gap + s, pos.Y + h / 2f);
        DrawShield(dl, c, cen, s, Widgets.U32(UiTheme.WithAlpha(t.Bg, 0.8f)));
        if (pending)
        {
            // dimmed shield, spinning arc
            dl.AddRectFilled(pos, pos + size, Widgets.U32(UiTheme.WithAlpha(t.Panel, 0.45f)), t.Rounding);
            var a0 = (float)(c.Frame.Time * 4.0 % (Math.PI * 2));
            dl.PathArcTo(cen, s * 1.35f, a0, a0 + MathF.PI * 1.2f, 16);
            dl.PathStroke(Widgets.U32(t.Warn), ImDrawFlags.None, MathF.Max(2f, s * 0.18f));
        }
        var textX = cen.X + s + c.M.Gap * (pending ? 1.3f : 0.8f);
        var col = active ? t.Good : error ? t.Bad : pending ? t.TextMuted : t.Text;
        var text = Widgets.Ellipsis(label, pos.X + size.X - textX - c.M.Gap);
        var tm = ImGui.CalcTextSize(text);
        dl.AddText(new Vector2(textX, pos.Y + (h - tm.Y) / 2f), Widgets.U32(col), text);
        return clicked && !pending;
    }
}
