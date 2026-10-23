using System.Numerics;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// theme picker, UI scale and theme editor
public sealed class AppearancePage
{
    bool _editing;
    string _baseName = "";
    readonly Dictionary<string, Vector4> _colors = new();
    float _rounding, _alpha, _border;
    string _selToken = ThemeTokens.Accent;
    readonly byte[] _nameBuf = new byte[96];
    string? _note;
    double _noteUntil;

    string NameText()
    {
        var n = Array.IndexOf(_nameBuf, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_nameBuf, 0, n < 0 ? _nameBuf.Length : n).Trim();
    }

    UiTheme Draft() => new("draft", NameText().Length > 0 ? NameText() : _baseName, _rounding, _alpha, false, new Dictionary<string, Vector4>(_colors)) { BorderWidth = _border };

    bool _envApplied;

    public void Draw(UiContext c)
    {
        if (!_envApplied)
        {
            // screenshots: DVRM_UI_THEME_EDIT=1
            _envApplied = true;
            if (Environment.GetEnvironmentVariable("DVRM_UI_THEME_EDIT") == "1") StartEditing(c);
        }
        var committed = c.T;
        if (_editing)
        {
            // live preview: the page draws with the draft
            var draft = Draft();
            ImGuiTheme.Apply(draft, ImGui.GetStyle());
            c = new UiContext(c.Frame, c.M, c.Fonts, draft);
        }
        Widgets.Heading(c, "Оформление");
        Widgets.Space(c, 0.5f);

        if (_editing) DrawEditor(c, committed);
        else DrawPicker(c);

        if (_editing) ImGuiTheme.Apply(committed, ImGui.GetStyle());
    }

    void DrawPicker(UiContext c)
    {
        if (Widgets.BeginPanel(c, "##themes"))
        {
            Widgets.SectionLabel(c, "ТЕМА");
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

            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Создать на основе текущей", c.IsDashboard ? 330 : 260, accent: true)) StartEditing(c);
            ImGui.SameLine(0, c.M.Gap);
            if (Widgets.BigButton(c, "Обновить список", c.IsDashboard ? 220 : 170)) ThemeStore.Shared.Reload();
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Свои темы лежат в " + ThemeStore.UserDir + ". Файл с тем же id, что у встроенной, заменяет её.");
            ImGui.PopFont();
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##scale"))
        {
            Widgets.SectionLabel(c, "МАСШТАБ ИНТЕРФЕЙСА");
            var scale = UiPrefs.Scale * 100f;
            if (Widgets.StepSliderRow(c, "##uiscale", "Масштаб", ref scale, UiPrefs.ScaleMin * 100f, UiPrefs.ScaleMax * 100f, 5f, "%.0f %%"))
                UiPrefs.Scale = scale / 100f;
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Для дашборда и окна на рабочем столе. Часы и клавиатура масштабируются своим размером.");
            ImGui.PopFont();
        }
        Widgets.EndPanel();
    }

    void StartEditing(UiContext c)
    {
        var t = c.T;
        _colors.Clear();
        foreach (var tok in ThemeTokens.All) _colors[tok] = t[tok];
        _rounding = t.Rounding;
        _alpha = t.PanelAlpha;
        _border = t.BorderWidth;
        _baseName = t.Name;
        Array.Clear(_nameBuf);
        _selToken = ThemeTokens.Accent;
        _editing = true;
    }

    void Note(UiContext c, string text)
    {
        _note = text;
        _noteUntil = c.Frame.Time + 6;
    }

    unsafe void DrawEditor(UiContext c, UiTheme committed)
    {
        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.5f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##eleft", leftW, avail.Y);
        if (Widgets.BeginPanel(c, "##etokens"))
        {
            Widgets.SectionLabel(c, "НОВАЯ ТЕМА НА ОСНОВЕ: " + _baseName.ToUpperInvariant());
            var w = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(w);
            fixed (byte* p = _nameBuf)
                ImGui.InputTextWithHint("##tname", "Название темы", p, (nuint)_nameBuf.Length, ImGuiInputTextFlags.None);
            Widgets.Space(c, 0.5f);

            // token rows: swatch + name
            var rowH = c.M.RowH * 0.8f;
            var dl = ImGui.GetWindowDrawList();
            foreach (var (tok, title) in ThemeEditor.TokenTitles)
            {
                ImGui.PushID(tok);
                var start = ImGui.GetCursorScreenPos();
                var rowW = ImGui.GetContentRegionAvail().X;
                if (ImGui.Selectable("##row", _selToken == tok, ImGuiSelectableFlags.None, new Vector2(rowW, rowH))) _selToken = tok;
                var after = ImGui.GetCursorScreenPos();
                var sw = rowH - c.M.Gap * 0.6f;
                var smin = start + new Vector2(c.M.Gap * 0.5f, c.M.Gap * 0.3f);
                dl.AddRectFilled(smin, smin + new Vector2(sw * 1.6f, sw), Widgets.U32(_colors[tok]), c.T.Rounding * 0.5f);
                dl.AddRect(smin, smin + new Vector2(sw * 1.6f, sw), Widgets.U32(c.T.PanelBorder), c.T.Rounding * 0.5f);
                ImGui.SetCursorScreenPos(new Vector2(smin.X + sw * 1.6f + c.M.Gap, start.Y + (rowH - c.M.FontSize) / 2f));
                ImGui.TextUnformatted(title);
                ImGui.SameLine(0, c.M.Gap);
                Widgets.Small(c, ThemeEditor.Hex(_colors[tok]));
                Widgets.EndOverlap(after);
                ImGui.PopID();
            }
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Лазер и курсор рисует SteamVR-часть: цвета сохраняются в теме и подхватятся позже.");
            ImGui.PopFont();
        }
        Widgets.EndPanel();
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##eright", rightW, avail.Y);
        if (Widgets.BeginPanel(c, "##epicker"))
        {
            var title = ThemeEditor.TokenTitles.First(t => t.Token == _selToken).Title;
            Widgets.SectionLabel(c, title.ToUpperInvariant());
            var col = _colors[_selToken];
            var pw = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(pw);
            const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoSmallPreview
                | ImGuiColorEditFlags.PickerHueBar | ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoLabel;
            if (ImGui.ColorPicker4("##picker", ref col, flags)) _colors[_selToken] = new Vector4(col.X, col.Y, col.Z, 1f);
            Widgets.Space(c, 0.5f);

            Widgets.SectionLabel(c, "ФОРМА");
            var labelW = c.IsDashboard ? 190f : 150f;
            Widgets.SliderRow(c, "##rounding", "Скругление", ref _rounding, 0f, 24f, "%.0f px", labelW);
            var alpha = _alpha * 100f;
            if (Widgets.SliderRow(c, "##alpha", "Непрозрачность", ref alpha, 10f, 100f, "%.0f %%", labelW)) _alpha = alpha / 100f;
            Widgets.SliderRow(c, "##border", "Рамка", ref _border, 0f, 6f, "%.0f px", labelW);

            Widgets.SectionLabel(c, "КОНТРАСТ");
            var draft = Draft();
            foreach (var (fg, bg) in ThemeEditor.Pairs)
            {
                var ratio = ThemeEditor.Contrast(draft[fg], draft[bg]);
                var ok = ratio >= ThemeEditor.MinContrast;
                var fgT = ThemeEditor.TokenTitles.First(t => t.Token == fg).Title;
                var bgT = ThemeEditor.TokenTitles.First(t => t.Token == bg).Title;
                Widgets.Dot(c, ok ? c.T.Good : c.T.Bad);
                Widgets.Colored(ok ? c.T.Text : c.T.Bad, $"{fgT} / {bgT}: {ratio:0.0}:1");
            }
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Норма 4.5:1. Плохая пара сохраняется с предупреждением.");
            ImGui.PopFont();

            Widgets.Space(c, 0.5f);
            var name = NameText();
            if (Widgets.BigButton(c, "Сохранить", c.IsDashboard ? 200 : 150, accent: true, enabled: name.Length > 0))
            {
                var bad = ThemeEditor.BadPairs(draft);
                var id = ThemeEditor.Save(draft, name);
                c.Backend.SetTheme(id);
                _editing = false;
                if (bad.Count > 0) Note(c, $"Тема сохранена, но {bad.Count} пар(ы) ниже 4.5:1");
            }
            ImGui.SameLine(0, c.M.Gap);
            if (Widgets.BigButton(c, "Отмена", c.IsDashboard ? 200 : 150)) _editing = false;
            if (name.Length == 0) Widgets.Small(c, "Введите название, чтобы сохранить");
        }
        Widgets.EndPanel();
        Widgets.EndColumn();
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
        dl.AddRect(p, p + ps, Widgets.U32(t.PanelBorder), inner * 0.6f, ImDrawFlags.None, MathF.Max(1f, t.BorderWidth * 0.5f));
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
