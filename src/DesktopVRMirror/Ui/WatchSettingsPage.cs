using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using DesktopVRMirror.Watch;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// watch settings, presets and layout editor
public sealed class WatchSettingsPage
{
    static readonly string[] HandNames = { "Левая", "Правая" };
    static readonly string[] SideNames = { "Тыльная", "Внутренняя" };
    static readonly string[] VisNames = { "Всегда", "По повороту", "По кнопке" };
    static readonly string[] SizeNames = { "1x1", "2x1", "2x2", "Ширина" };
    static readonly string[] Axes = { "X", "Y", "Z" };
    const int MaxCols = 6, MaxRows = 4;

    readonly WatchRenderer _preview = new();
    string? _presetChoice;
    int _selWidget = -1;
    (int X, int Y)? _selCell;
    string? _note;
    double _noteUntil;

    bool _envApplied;

    public void Draw(UiContext c)
    {
        WatchPresets.EnsureInitialized(c.Backend);
        if (!_envApplied)
        {
            // screenshots: DVRM_UI_WATCH_PRESET=<preset id>
            _envApplied = true;
            var env = Environment.GetEnvironmentVariable("DVRM_UI_WATCH_PRESET");
            if (!string.IsNullOrEmpty(env)) Set(c, WatchPresets.Apply(c.Backend.State.Watch, WatchPresets.Find(env)));
            // screenshots: DVRM_UI_USER_PRESET=<name> saves one
            var user = Environment.GetEnvironmentVariable("DVRM_UI_USER_PRESET");
            if (!string.IsNullOrEmpty(user)) c.Backend.SaveWatchPreset(user);
        }
        var w = c.Backend.State.Watch;
        Widgets.Heading(c, "Часы");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.46f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##wleft", leftW, avail.Y);
        DrawSettings(c, w);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##wright", rightW, avail.Y);
        DrawEditor(c, w);
        Widgets.EndColumn();
    }

    static void Set(UiContext c, WatchSettings w) => c.Backend.SetWatch(w);

    void Note(UiContext c, string text)
    {
        _note = text;
        _noteUntil = c.Frame.Time + 4;
    }

    // settings column

    void DrawSettings(UiContext c, WatchSettings w)
    {
        if (Widgets.BeginPanel(c, "##wmain"))
        {
            Widgets.SectionLabel(c, "ЧАСЫ");
            var enabled = w.Enabled;
            if (Widgets.ToggleRow(c, "##enabled", "Показывать часы", ref enabled, "Выключенные часы ничего не тратят"))
                Set(c, w with { Enabled = enabled });

            Widgets.Small(c, "Рука");
            var hand = Widgets.Segmented(c, "hand", HandNames, w.Hand == AnchorKind.RightHand ? 1 : 0);
            if (hand >= 0) Set(c, w with { Hand = hand == 1 ? AnchorKind.RightHand : AnchorKind.LeftHand });

            Widgets.Space(c, 0.5f);
            Widgets.Small(c, "Сторона запястья");
            var side = Widgets.Segmented(c, "side", SideNames, (int)w.Side);
            if (side >= 0) Set(c, w with { Side = (WatchSide)side });

            Widgets.Space(c, 0.5f);
            Widgets.Small(c, "Когда видны");
            var vis = Widgets.Segmented(c, "vis", VisNames, (int)w.Visibility);
            if (vis >= 0) Set(c, w with { Visibility = (WatchVisibility)vis });
            if (w.Visibility == WatchVisibility.Button)
                Widgets.MutedWrapped(c, "Кнопка назначается в SteamVR Input: действие \"Показать часы\", по умолчанию не привязано.");
            if (w.Visibility == WatchVisibility.WristTurn)
            {
                var ang = w.WristAngleDeg;
                if (Widgets.SliderRow(c, "##wrist", "Угол показа", ref ang, Limits.WristAngleMin, Limits.WristAngleMax, "%.0f град."))
                    Set(c, w with { WristAngleDeg = ang });
            }

            Widgets.Space(c, 0.5f);
            var clickable = w.Clickable;
            if (Widgets.ToggleRow(c, "##clickable", "Кликабельные", ref clickable, "Выключено: лазер проходит сквозь, кнопки скрыты"))
                Set(c, w with { Clickable = clickable });

            var locked = w.Locked;
            if (Widgets.ToggleRow(c, "##locked", "Заблокировать часы", ref locked, null, true, 0, c.M.RowH * 0.8f))
                Set(c, w with { Locked = locked });
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Выключено: часы можно схватить grip'ом лазером другой руки и передвинуть по руке, курок + стик меняет размер");
            ImGui.PopFont();
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##wsize"))
        {
            Widgets.SectionLabel(c, "РАЗМЕР И ПОЛОЖЕНИЕ");
            var labelW = c.IsDashboard ? 150f : 115f;
            var cm = w.WidthMeters * 100f;
            if (Widgets.StepSliderRow(c, "##width", "Ширина", ref cm, 5f, 40f, 0.5f, "%.1f см", labelW))
                Set(c, w with { WidthMeters = cm / 100f });
            var alpha = w.Alpha * 100f;
            if (Widgets.SliderRow(c, "##alpha", "Непрозрачность", ref alpha, Limits.AlphaMin * 100f, 100f, "%.0f %%", labelW))
                Set(c, w with { Alpha = alpha / 100f });

            Widgets.Section(c, "СМЕЩЕНИЕ, СМ");
            var off = w.Offset;
            var offChanged = false;
            for (var i = 0; i < 3; i++)
            {
                var v = off[i] * 100f;
                if (Widgets.StepSliderRow(c, "##off" + i, Axes[i], ref v, -Limits.HandOffsetMax * 100f, Limits.HandOffsetMax * 100f, 0.5f, "%.1f см", labelW * 0.4f))
                {
                    off[i] = v / 100f;
                    offChanged = true;
                }
            }
            if (offChanged) Set(c, w with { Offset = off });

            Widgets.Section(c, "ПОВОРОТ, ГРАДУСЫ");
            var rot = w.RotationDeg;
            var rotChanged = false;
            for (var i = 0; i < 3; i++)
            {
                var v = rot[i];
                if (Widgets.StepSliderRow(c, "##rot" + i, Axes[i], ref v, -180f, 180f, 1f, "%.0f", labelW * 0.4f))
                {
                    rot[i] = v;
                    rotChanged = true;
                }
            }
            if (rotChanged) Set(c, w with { RotationDeg = rot });
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##wpreset"))
        {
            Widgets.SectionLabel(c, "ПРЕСЕТ");
            var presets = WatchPresets.All;
            var choiceId = _presetChoice ?? w.PresetId;
            var idx = -1;
            for (var i = 0; i < presets.Count; i++)
                if (presets[i].Id == choiceId) idx = i;
            var names = presets.Select(p => p.Name).ToArray();
            var pick = Widgets.Segmented(c, "preset", names, idx);
            if (pick >= 0) _presetChoice = presets[pick].Id;
            var chosen = WatchPresets.Find(_presetChoice ?? w.PresetId);
            Widgets.MutedWrapped(c, chosen.Description + (chosen.Clickable ? " Кликабельные." : " Некликабельные."));
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Применить", c.IsDashboard ? 220 : 170, accent: true))
            {
                Set(c, WatchPresets.Apply(w, chosen));
                c.Backend.SetWatchPage(0);
                _selWidget = -1;
                _selCell = null;
            }
            if (chosen.Id != w.PresetId)
            {
                ImGui.SameLine(0, c.M.Gap);
                Widgets.Small(c, "Сейчас: " + WatchPresets.Find(w.PresetId).Name);
            }
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        DrawUserPresets(c);
    }

    readonly byte[] _nameBuf = new byte[96];

    string NameText()
    {
        var n = Array.IndexOf(_nameBuf, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_nameBuf, 0, n < 0 ? _nameBuf.Length : n).Trim();
    }

    unsafe void DrawUserPresets(UiContext c)
    {
        if (!Widgets.BeginPanel(c, "##wuser"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "МОИ ПРЕСЕТЫ");
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, "Сохраняются раскладка, сетка, кликабельность, размер, смещение и поворот на руке.");
        ImGui.PopFont();
        Widgets.Space(c, 0.25f);

        var btnW = c.IsDashboard ? 250f : 190f;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(avail - btnW - c.M.Gap);
        fixed (byte* p = _nameBuf)
            ImGui.InputTextWithHint("##pname", "Название пресета", p, (nuint)_nameBuf.Length, ImGuiInputTextFlags.None);
        ImGui.SameLine(0, c.M.Gap);
        var name = NameText();
        if (Widgets.BigButton(c, "Сохранить текущие", btnW, accent: true, enabled: name.Length > 0))
        {
            c.Backend.SaveWatchPreset(name);
            Array.Clear(_nameBuf);
        }

        var presets = c.State.WatchUserPresets;
        Widgets.Space(c, 0.5f);
        if (presets.Count == 0) Widgets.Small(c, "Пока нет сохранённых пресетов");
        foreach (var p in presets)
        {
            ImGui.PushID(p.Name);
            var w = ImGui.GetContentRegionAvail().X;
            Widgets.Bold(c, Widgets.Ellipsis(p.Name, w));
            var bw = (w - c.M.Gap * 2) / 3f;
            if (Widgets.BigButton(c, "Применить", bw, accent: true))
            {
                Set(c, p.Watch);
                c.Backend.SetWatchPage(0);
                _selWidget = -1;
                _selCell = null;
            }
            ImGui.SameLine(0, c.M.Gap);
            // overwrite with current watch
            if (Widgets.BigButton(c, "Сохранить", bw)) c.Backend.SaveWatchPreset(p.Name);
            ImGui.SameLine(0, c.M.Gap);
            if (Widgets.BigButton(c, "Удалить", bw, danger: true)) c.Backend.DeleteWatchPreset(p.Name);
            Widgets.Space(c, 0.4f);
            ImGui.PopID();
        }
        Widgets.EndPanel();
    }

    // editor column

    static bool Fits(IReadOnlyList<WatchWidget> widgets, int x, int y, int ww, int hh, int cols, int rows, int ignore)
    {
        if (x < 0 || y < 0 || x + ww > cols || y + hh > rows) return false;
        for (var i = 0; i < widgets.Count; i++)
        {
            if (i == ignore) continue;
            var o = widgets[i];
            if (x < o.X + o.W && x + ww > o.X && y < o.Y + o.H && y + hh > o.Y) return false;
        }
        return true;
    }

    static (int X, int Y)? FindSpot(IReadOnlyList<WatchWidget> widgets, int ww, int hh, int cols, int rows)
    {
        for (var y = 0; y <= rows - hh; y++)
            for (var x = 0; x <= cols - ww; x++)
                if (Fits(widgets, x, y, ww, hh, cols, rows, -1)) return (x, y);
        return null;
    }

    static WatchSettings WithPage(WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets)
    {
        var pages = w.Pages.ToList();
        while (pages.Count <= page) pages.Add(new WatchPage(Array.Empty<WatchWidget>()));
        pages[page] = new WatchPage(widgets);
        return w with { Pages = pages };
    }

    static bool Covered(IReadOnlyList<WatchWidget> widgets, int x, int y) =>
        widgets.Any(o => x >= o.X && x < o.X + o.W && y >= o.Y && y < o.Y + o.H);

    void DrawEditor(UiContext c, WatchSettings w)
    {
        var pages = w.Pages;
        var page = pages.Count == 0 ? 0 : Math.Clamp(c.State.WatchStatus.Page, 0, pages.Count - 1);
        var widgets = pages.Count == 0 ? Array.Empty<WatchWidget>() : pages[page].Widgets;
        if (_selWidget >= widgets.Count) _selWidget = -1;

        if (!Widgets.BeginPanel(c, "##weditor", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "РЕДАКТОР");

        // page row
        var btn = c.M.RowH * 0.7f;
        var y0 = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(y0 + (btn - c.M.FontSize) / 2f);
        Widgets.Muted(c, $"Страница {page + 1} из {Math.Max(1, pages.Count)}");
        ImGui.SameLine(0, c.M.Gap);
        ImGui.SetCursorPosY(y0);
        if (Widgets.BigButton(c, "<", btn, enabled: page > 0)) c.Backend.SetWatchPage(page - 1);
        ImGui.SameLine(0, c.M.Gap * 0.5f);
        if (Widgets.BigButton(c, ">", btn, enabled: page < pages.Count - 1)) c.Backend.SetWatchPage(page + 1);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "+ стр.", btn * 2.2f))
        {
            var list = pages.ToList();
            list.Add(new WatchPage(Array.Empty<WatchWidget>()));
            Set(c, w with { Pages = list });
            c.Backend.SetWatchPage(list.Count - 1);
            _selWidget = -1;
        }
        ImGui.SameLine(0, c.M.Gap * 0.5f);
        if (Widgets.BigButton(c, "- стр.", btn * 2.2f, danger: true, enabled: pages.Count > 1))
        {
            var list = pages.ToList();
            list.RemoveAt(page);
            Set(c, w with { Pages = list });
            c.Backend.SetWatchPage(Math.Clamp(page, 0, list.Count - 1));
            _selWidget = -1;
        }

        Widgets.Space(c, 0.5f);
        DrawPreview(c, w, page, widgets);
        Widgets.Space(c, 0.5f);

        // grid size, explicit positions
        var gx = ImGui.GetCursorPosX();
        var gy = ImGui.GetCursorPosY();
        var textY = gy + (btn - c.M.FontSize) / 2f;
        ImGui.SetCursorPos(new Vector2(gx, textY));
        Widgets.Muted(c, "Сетка");
        var lx = gx + ImGui.CalcTextSize("Сетка").X + c.M.Gap;
        ImGui.SetCursorPos(new Vector2(lx, gy));
        GridStepper(c, w, widgets, btn, true, out var sw);
        lx += sw + c.M.Gap;
        ImGui.SetCursorPos(new Vector2(lx, textY));
        Widgets.Muted(c, "x");
        lx += ImGui.CalcTextSize("x").X + c.M.Gap;
        ImGui.SetCursorPos(new Vector2(lx, gy));
        GridStepper(c, w, widgets, btn, false, out _);

        Widgets.Space(c, 0.5f);
        if (_selWidget >= 0) DrawTools(c, w, page, widgets);
        else Widgets.Small(c, _selCell != null ? "Ячейка выбрана: добавьте виджет из каталога" : "Выберите виджет на сетке или ячейку для добавления");

        if (_note != null && c.Frame.Time < _noteUntil) Widgets.Note(c, c.T.Warn, _note);

        Widgets.Section(c, "КАТАЛОГ");
        DrawCatalog(c, w, page, widgets);
        Widgets.EndPanel();
    }

    void DrawPreview(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets)
    {
        var maxCell = c.IsDashboard ? 92f : 84f;
        var availW = ImGui.GetContentRegionAvail().X;
        var cell = MathF.Floor(MathF.Min(availW / w.Cols, maxCell));
        var origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var g = WatchRenderer.Gap(cell);
        var r = cell * 0.12f;

        // empty cells
        for (var y = 0; y < w.Rows; y++)
            for (var x = 0; x < w.Cols; x++)
            {
                if (Covered(widgets, x, y)) continue;
                var min = origin + new Vector2(x * cell + g, y * cell + g);
                var max = origin + new Vector2((x + 1) * cell - g, (y + 1) * cell - g);
                var selected = _selCell == (x, y);
                if (selected) dl.AddRectFilled(min, max, Widgets.U32(UiTheme.WithAlpha(c.T.Accent, 0.25f)), r);
                dl.AddRect(min, max, Widgets.U32(selected ? c.T.Accent : UiTheme.Mix(c.T.Panel, c.T.Text, 0.12f)), r);
            }

        var frame = new WatchRenderer.Frame
        {
            Backend = c.Backend,
            State = c.State,
            T = c.T,
            Fonts = c.Fonts,
            Origin = origin,
            Cell = cell,
            Interactive = false,
            ShowAll = true,
            Time = c.Frame.Time,
        };
        _preview.Draw(frame, widgets);

        // hit areas
        for (var i = 0; i < widgets.Count; i++)
        {
            var (min, max) = WatchRenderer.TileRect(frame, widgets[i]);
            ImGui.SetCursorScreenPos(min);
            ImGui.PushID(i);
            if (ImGui.InvisibleButton("##w", max - min))
            {
                _selWidget = i;
                _selCell = null;
            }
            ImGui.PopID();
            if (_selWidget == i) dl.AddRect(min, max, Widgets.U32(c.T.Accent), r, ImDrawFlags.None, 3f);
            else if (!w.Clickable && WatchCatalog.IsButton(widgets[i].Type))
                dl.AddRectFilled(min, max, Widgets.U32(UiTheme.WithAlpha(c.T.Bg, 0.55f)), r);
        }
        for (var y = 0; y < w.Rows; y++)
            for (var x = 0; x < w.Cols; x++)
            {
                if (Covered(widgets, x, y)) continue;
                ImGui.SetCursorScreenPos(origin + new Vector2(x * cell, y * cell));
                ImGui.PushID(y * MaxCols + x + 1000);
                if (ImGui.InvisibleButton("##c", new Vector2(cell, cell)))
                {
                    _selCell = (x, y);
                    _selWidget = -1;
                }
                ImGui.PopID();
            }
        Widgets.EndOverlap(origin + new Vector2(0, w.Rows * cell + c.M.Gap * 0.5f));
    }

    void GridStepper(UiContext c, WatchSettings w, IReadOnlyList<WatchWidget> widgets, float btn, bool cols, out float width)
    {
        var value = cols ? w.Cols : w.Rows;
        var max = cols ? MaxCols : MaxRows;
        var delta = Widgets.IntStepper(c, cols ? "cols" : "rows", value, 1, max, btn, out width);
        if (delta == 0) return;
        var n = value + delta;
        var ok = delta > 0 || widgets.All(o => cols ? o.X + o.W <= n : o.Y + o.H <= n);
        if (ok) Set(c, cols ? w with { Cols = n } : w with { Rows = n });
        else Note(c, "Сначала уберите виджеты за новой границей");
    }

    void DrawTools(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets)
    {
        var wd = widgets[_selWidget];
        Widgets.Bold(c, WatchCatalog.Title(wd.Type, c.Backend.Actions));
        ImGui.SameLine(0, c.M.Gap);
        Widgets.Small(c, $"{wd.W}x{wd.H}, ячейка {wd.X + 1},{wd.Y + 1}");
        if (!w.Clickable && WatchCatalog.IsButton(wd.Type))
            Widgets.Small(c, "Скрыт: часы некликабельные");

        var sizeIdx = wd.W == w.Cols && wd.H == 1 && w.Cols > 2 ? 3 : wd is { W: 1, H: 1 } ? 0 : wd is { W: 2, H: 1 } ? 1 : wd is { W: 2, H: 2 } ? 2 : -1;
        var pick = Widgets.Segmented(c, "size", SizeNames, sizeIdx);
        if (pick >= 0)
        {
            var (nw, nh) = pick switch { 0 => (1, 1), 1 => (2, 1), 2 => (2, 2), _ => (w.Cols, 1) };
            var nx = Math.Min(wd.X, w.Cols - nw);
            if (nx >= 0 && Fits(widgets, nx, wd.Y, nw, nh, w.Cols, w.Rows, _selWidget))
                Replace(c, w, page, widgets, wd with { X = nx, W = nw, H = nh });
            else Note(c, "Нет места для такого размера");
        }

        var avail = ImGui.GetContentRegionAvail().X;
        var bw = (avail - c.M.Gap * 4) / 5f;
        var moves = new (string Label, int Dx, int Dy)[] { ("←", -1, 0), ("→", 1, 0), ("↑", 0, -1), ("↓", 0, 1) };
        foreach (var (label, dx, dy) in moves)
        {
            var can = Fits(widgets, wd.X + dx, wd.Y + dy, wd.W, wd.H, w.Cols, w.Rows, _selWidget);
            if (Widgets.BigButton(c, label, bw, enabled: can)) Replace(c, w, page, widgets, wd with { X = wd.X + dx, Y = wd.Y + dy });
            ImGui.SameLine(0, c.M.Gap);
        }
        if (Widgets.BigButton(c, "Удалить", bw, danger: true))
        {
            var list = widgets.ToList();
            list.RemoveAt(_selWidget);
            Set(c, WithPage(w, page, list));
            _selWidget = -1;
        }

        if (wd.Type == WatchCatalog.Time)
        {
            var rowH = c.M.RowH * 0.75f;
            var h12 = Opt(wd, WatchCatalog.OptFormat12);
            if (Widgets.ToggleRow(c, "##h12", "12-часовой формат", ref h12, null, true, 0, rowH)) SetOpt(c, w, page, widgets, wd, WatchCatalog.OptFormat12, h12);
            var sec = Opt(wd, WatchCatalog.OptSeconds);
            if (Widgets.ToggleRow(c, "##sec", "Показывать секунды", ref sec, null, true, 0, rowH)) SetOpt(c, w, page, widgets, wd, WatchCatalog.OptSeconds, sec);
        }

        if (WatchCatalog.HasView(wd.Type))
        {
            Widgets.Small(c, "Вид");
            var views = new[] { "number", "bar", "graph" };
            var cur = wd.Options.TryGetValue(WatchCatalog.OptView, out var v) ? Array.IndexOf(views, v) : 0;
            var viewPick = Widgets.Segmented(c, "view", ViewNames, cur < 0 ? 0 : cur);
            if (viewPick >= 0) SetOptValue(c, w, page, widgets, wd, WatchCatalog.OptView, views[viewPick]);
        }
    }

    static readonly string[] ViewNames = { "Число", "Полоса", "График" };

    static bool Opt(WatchWidget w, string key) => w.Options.TryGetValue(key, out var v) && v == "true";

    void SetOptValue(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets, WatchWidget wd, string key, string value)
    {
        var opts = new Dictionary<string, string>(wd.Options) { [key] = value };
        Replace(c, w, page, widgets, wd with { Options = opts });
    }

    void SetOpt(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets, WatchWidget wd, string key, bool value)
    {
        var opts = new Dictionary<string, string>(wd.Options) { [key] = value ? "true" : "false" };
        Replace(c, w, page, widgets, wd with { Options = opts });
    }

    void Replace(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets, WatchWidget replacement)
    {
        var list = widgets.ToList();
        list[_selWidget] = replacement;
        Set(c, WithPage(w, page, list));
    }

    void DrawCatalog(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets)
    {
        var h = MathF.Max(c.M.RowH * 2.5f, ImGui.GetContentRegionAvail().Y);
        Widgets.BeginColumn(c, "##catalog", 0, h);
        var btnW = c.IsDashboard ? 130f : 100f;
        var rowH = c.M.RowH * 0.75f;
        WidgetGroup? group = null;
        foreach (var kind in WatchCatalog.All)
        {
            if (kind.Group != group)
            {
                group = kind.Group;
                Widgets.Small(c, group == WidgetGroup.Info ? "ИНФОРМАЦИЯ" : "КНОПКИ");
            }
            ImGui.PushID(kind.Type);
            var avail = ImGui.GetContentRegionAvail().X;
            var y = ImGui.GetCursorPosY();
            ImGui.SetCursorPosY(y + (rowH - c.M.FontSize) / 2f);
            ImGui.TextUnformatted(Widgets.Ellipsis(WatchCatalog.Title(kind.Type, c.Backend.Actions), avail - btnW - c.M.Gap * 2));
            ImGui.SameLine(0, 0);
            ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + avail - btnW - ImGui.GetCursorPosX() + ImGui.GetStyle().WindowPadding.X, y));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(c.M.FramePadding.X, (rowH - c.M.FontSize) / 2f));
            if (ImGui.Button("Добавить", new Vector2(btnW, rowH))) AddWidget(c, w, page, widgets, kind);
            ImGui.PopStyleVar();
            ImGui.PopID();
        }
        Widgets.EndColumn();
    }

    void AddWidget(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets, WidgetKind kind)
    {
        var ww = Math.Min(kind.DefaultW, w.Cols);
        var hh = Math.Min(kind.DefaultH, w.Rows);
        (int X, int Y)? spot = null;
        if (_selCell is { } sc && Fits(widgets, sc.X, sc.Y, ww, hh, w.Cols, w.Rows, -1)) spot = sc;
        spot ??= FindSpot(widgets, ww, hh, w.Cols, w.Rows);
        if (spot == null && (ww > 1 || hh > 1))
        {
            // fall back to 1x1
            spot = FindSpot(widgets, 1, 1, w.Cols, w.Rows);
            if (spot != null) (ww, hh) = (1, 1);
        }
        if (spot == null)
        {
            Note(c, "Нет свободного места: увеличьте сетку или добавьте страницу");
            return;
        }
        var list = widgets.ToList();
        list.Add(new WatchWidget(kind.Type, spot.Value.X, spot.Value.Y, ww, hh));
        Set(c, WithPage(w, page, list));
        _selWidget = list.Count - 1;
        _selCell = null;
    }
}
