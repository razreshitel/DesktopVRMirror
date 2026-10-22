using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

public enum UiIcon { Cursor, Lock, Unlock, Through, Eye, EyeOff, Trash }

// compact icon + label toggles, laser-sized
public static class IconButtons
{
    // Segoe Fluent Icons / MDL2 code points
    static string Glyph(UiIcon icon) => icon switch
    {
        UiIcon.Cursor => "",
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

    public static bool Draw(UiContext c, string id, UiIcon icon, string label, bool active, bool danger = false, bool enabled = true)
    {
        var size = new Vector2(Width(c, label), Height(c));
        var pos = ImGui.GetCursorScreenPos();
        if (!enabled) ImGui.BeginDisabled();
        var clicked = ImGui.InvisibleButton(id, size);
        if (!enabled) ImGui.EndDisabled();
        var hovered = enabled && ImGui.IsItemHovered();
        var held = enabled && ImGui.IsItemActive();
        var t = c.T;
        var fill = danger ? UiTheme.Mix(t.Panel, t.Bad, 0.35f) : active ? t.Accent : UiTheme.Mix(t.Panel, t.Text, 0.08f);
        if (held) fill = t.Accent;
        else if (hovered) fill = UiTheme.Mix(fill, t.Text, 0.12f);
        if (!enabled) fill = UiTheme.WithAlpha(fill, 0.5f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, Widgets.U32(fill), t.Rounding * 0.75f);
        var col = active || held ? t.AccentText : t.Text;
        if (!enabled) col = t.TextMuted;

        // label at the bottom, glyph in the space above
        var labelY = pos.Y + size.Y - c.M.SmallSize - c.M.Gap * 0.5f;
        var glyphSize = MathF.Round(size.Y * 0.44f);
        var glyphTop = pos.Y + (labelY - c.M.Gap * 0.6f - pos.Y - glyphSize) / 2f;
        if (c.Fonts.HasIcons)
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
            case UiIcon.Cursor:
                dl.AddTriangleFilled(cen + new Vector2(-0.55f * s, -s), cen + new Vector2(-0.55f * s, 0.6f * s), cen + new Vector2(0.6f * s, 0.1f * s), col);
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
}
