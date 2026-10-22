using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// theme picker
public sealed class AppearancePage
{
    public void Draw(UiContext c)
    {
        Widgets.Heading(c, "Оформление");
        Widgets.Space(c, 0.5f);

        if (Widgets.BeginPanel(c, "##themes"))
        {
            Widgets.Section(c, "ТЕМА");
            Widgets.Small(c, "Применяется сразу ко всем оверлеям и панелям.");
            Widgets.Space(c, 0.5f);

            var themes = ThemeStore.Shared.All;
            var avail = ImGui.GetContentRegionAvail().X;
            var cardW = c.IsDashboard ? 300f : 240f;
            var cardH = CardHeight(c);
            var perRow = Math.Max(1, (int)((avail + c.M.Gap) / (cardW + c.M.Gap)));
            var origin = ImGui.GetCursorScreenPos();
            for (var i = 0; i < themes.Count; i++)
            {
                var t = themes[i];
                var col = i % perRow;
                var row = i / perRow;
                ImGui.SetCursorScreenPos(origin + new Vector2(col * (cardW + c.M.Gap), row * (cardH + c.M.Gap)));
                DrawCard(c, t, cardW, cardH, string.Equals(t.Id, c.State.ThemeId, StringComparison.OrdinalIgnoreCase));
            }
            var rows = (themes.Count + perRow - 1) / perRow;
            Widgets.EndOverlap(origin + new Vector2(0, rows * (cardH + c.M.Gap)));
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##userthemes"))
        {
            Widgets.Section(c, "СВОИ ТЕМЫ");
            Widgets.MutedWrapped(c, "Положите JSON темы в папку ниже. Файл с тем же id, что у встроенной темы, заменяет её.");
            ImGui.TextWrapped(ThemeStore.UserDir);
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Обновить список", c.IsDashboard ? 300 : 220))
                ThemeStore.Shared.Reload();
        }
        Widgets.EndPanel();
    }

    static float SwatchHeight(UiContext c) => c.M.RowH * 0.8f;

    static float CardHeight(UiContext c) => SwatchHeight(c) + c.M.FontSize + c.M.SmallSize + c.M.Gap * 2.5f;

    // draws at cursor, no layout advance
    static void DrawCard(UiContext c, UiTheme t, float width, float h, bool current)
    {
        ImGui.PushID(t.Id);
        var swatchH = SwatchHeight(c);
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, h);

        var clicked = ImGui.InvisibleButton("##card", size);
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var rounding = c.T.Rounding;
        var bg = hovered ? UiTheme.Mix(c.T.Panel, c.T.Text, 0.06f) : UiTheme.Mix(c.T.Panel, c.T.Bg, 0.35f);
        var border = current ? c.T.Accent : c.T.PanelBorder;
        dl.AddRectFilled(start, start + size, Widgets.U32(bg), rounding);
        dl.AddRect(start, start + size, Widgets.U32(border), rounding, ImDrawFlags.None, current ? 2f : 1f);

        // preview strip from the theme itself
        var pad = c.M.Gap;
        var sw = new Vector2(start.X + pad, start.Y + pad);
        var swSize = new Vector2(width - pad * 2, swatchH);
        var inner = rounding * 0.6f;
        dl.AddRectFilled(sw, sw + swSize, Widgets.U32(t.Bg), inner);
        var p = new Vector2(sw.X + swSize.X * 0.08f, sw.Y + swSize.Y * 0.18f);
        var ps = new Vector2(swSize.X * 0.84f, swSize.Y * 0.64f);
        dl.AddRectFilled(p, p + ps, Widgets.U32(t.Panel), inner * 0.6f);
        dl.AddRect(p, p + ps, Widgets.U32(t.PanelBorder), inner * 0.6f);
        var lineY = p.Y + ps.Y * 0.35f;
        dl.AddRectFilled(new Vector2(p.X + ps.X * 0.08f, lineY - 2), new Vector2(p.X + ps.X * 0.5f, lineY + 2), Widgets.U32(t.Text), 2f);
        var line2 = p.Y + ps.Y * 0.65f;
        dl.AddRectFilled(new Vector2(p.X + ps.X * 0.08f, line2 - 2), new Vector2(p.X + ps.X * 0.35f, line2 + 2), Widgets.U32(t.TextMuted), 2f);
        var btn = new Vector2(p.X + ps.X * 0.62f, p.Y + ps.Y * 0.22f);
        dl.AddRectFilled(btn, btn + new Vector2(ps.X * 0.3f, ps.Y * 0.56f), Widgets.U32(t.Accent), inner * 0.5f);

        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, sw.Y + swatchH + c.M.Gap * 0.6f));
        Widgets.Bold(c, t.Name);
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, sw.Y + swatchH + c.M.Gap * 0.6f + c.M.FontSize + 2));
        Widgets.Small(c, current ? "Текущая" : t.BuiltIn ? "Встроенная" : "Своя");

        if (clicked && !current) c.Backend.SetTheme(t.Id);
        ImGui.PopID();
    }
}
