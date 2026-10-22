using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

public enum UiIcon { Cursor, Lock, Through, Eye, EyeOff, Trash }

// compact icon + label toggles, laser-sized
public static class IconButtons
{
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
        // glyph about 58% of the button height
        var s = size.Y * 0.28f;
        DrawIcon(dl, icon, new Vector2(pos.X + size.X / 2f, pos.Y + size.Y * 0.37f), s, Widgets.U32(col));
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        var tw = ImGui.CalcTextSize(label).X;
        dl.AddText(new Vector2(pos.X + (size.X - tw) / 2f, pos.Y + size.Y - c.M.SmallSize - c.M.Gap * 0.45f), Widgets.U32(col), label);
        ImGui.PopFont();
        return clicked;
    }

    // s: half extent
    static void DrawIcon(ImDrawListPtr dl, UiIcon icon, Vector2 cen, float s, uint col)
    {
        var th = MathF.Max(2.5f, s * 0.24f);
        switch (icon)
        {
            case UiIcon.Cursor:
                dl.AddTriangleFilled(cen + new Vector2(-0.55f * s, -s), cen + new Vector2(-0.55f * s, 0.6f * s), cen + new Vector2(0.6f * s, 0.1f * s), col);
                dl.AddLine(cen + new Vector2(0.05f * s, 0.25f * s), cen + new Vector2(0.45f * s, 0.95f * s), col, th * 1.3f);
                break;
            case UiIcon.Lock:
                dl.AddRectFilled(cen + new Vector2(-0.65f * s, -0.05f * s), cen + new Vector2(0.65f * s, 0.95f * s), col, s * 0.15f);
                dl.PathArcTo(cen + new Vector2(0, -0.1f * s), 0.42f * s, MathF.PI, MathF.PI * 2f, 12);
                dl.PathStroke(col, ImDrawFlags.None, th);
                break;
            case UiIcon.Through:
                dl.AddRect(cen + new Vector2(-0.45f * s, -0.7f * s), cen + new Vector2(0.45f * s, 0.7f * s), col, s * 0.1f, ImDrawFlags.None, th);
                dl.AddLine(cen + new Vector2(-1.05f * s, 0), cen + new Vector2(0.75f * s, 0), col, th);
                dl.AddTriangleFilled(cen + new Vector2(0.65f * s, -0.35f * s), cen + new Vector2(1.1f * s, 0), cen + new Vector2(0.65f * s, 0.35f * s), col);
                break;
            case UiIcon.Eye:
            case UiIcon.EyeOff:
                dl.PathArcTo(cen + new Vector2(0, 0.55f * s), 1.05f * s, MathF.PI * 1.22f, MathF.PI * 1.78f, 14);
                dl.PathStroke(col, ImDrawFlags.None, th);
                dl.PathArcTo(cen + new Vector2(0, -0.55f * s), 1.05f * s, MathF.PI * 0.22f, MathF.PI * 0.78f, 14);
                dl.PathStroke(col, ImDrawFlags.None, th);
                dl.AddCircleFilled(cen, 0.28f * s, col);
                if (icon == UiIcon.EyeOff) dl.AddLine(cen + new Vector2(-0.9f * s, 0.9f * s), cen + new Vector2(0.9f * s, -0.9f * s), col, th);
                break;
            case UiIcon.Trash:
                dl.AddLine(cen + new Vector2(-0.75f * s, -0.6f * s), cen + new Vector2(0.75f * s, -0.6f * s), col, th);
                dl.AddRectFilled(cen + new Vector2(-0.25f * s, -0.9f * s), cen + new Vector2(0.25f * s, -0.6f * s), col);
                dl.AddRect(cen + new Vector2(-0.55f * s, -0.4f * s), cen + new Vector2(0.55f * s, 0.9f * s), col, s * 0.1f, ImDrawFlags.None, th);
                dl.AddLine(cen + new Vector2(-0.18f * s, -0.15f * s), cen + new Vector2(-0.18f * s, 0.65f * s), col, th * 0.8f);
                dl.AddLine(cen + new Vector2(0.18f * s, -0.15f * s), cen + new Vector2(0.18f * s, 0.65f * s), col, th * 0.8f);
                break;
        }
    }
}
