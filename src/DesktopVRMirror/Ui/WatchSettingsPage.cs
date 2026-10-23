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
    static readonly string[] Axes = { "X", "Y", "Z" };
    const int MaxCols = 6, MaxRows = 4;

    readonly WatchRenderer _preview = new();
    readonly WatchRenderer _catalogPreview = new();
    int _selWidget = -1;
    (int X, int Y)? _selCell;
    bool _catalogOpen;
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
            // DVRM_UI_WATCH_CATALOG=1 opens the catalog
            if (Environment.GetEnvironmentVariable("DVRM_UI_WATCH_CATALOG") == "1")
            {
                _catalogOpen = true;
                _selCell = (0, 1);
            }
            // DVRM_UI_WATCH_SEL=<widget index> selects one
            if (int.TryParse(Environment.GetEnvironmentVariable("DVRM_UI_WATCH_SEL"), out var selIdx)) _selWidget = selIdx;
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

            var poke = w.TouchPress;
            if (Widgets.ToggleRow(c, "##poke", "Нажатие касанием другого контроллера", ref poke, "Выключено: только лазером", true, 0, c.M.RowH))
                Set(c, w with { TouchPress = poke });
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##wsize"))
        {
            Widgets.SectionLabel(c, "РАЗМЕР И ПОЛОЖЕНИЕ");
            var labelW = c.IsDashboard ? 170f : 130f;
            var cm = w.WidthMeters * 100f;
            if (Widgets.StepSliderRow(c, "##width", "Ширина сетки", ref cm, 5f, 40f, 0.5f, "%.1f см", labelW))
                Set(c, w with { WidthMeters = cm / 100f });
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Вся сетка целиком. Больше колонок: сетка шире, ячейки те же.");
            ImGui.PopFont();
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
        DrawPresets(c, w);
    }

    readonly byte[] _nameBuf = new byte[96];

    string NameText()
    {
        var n = Array.IndexOf(_nameBuf, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_nameBuf, 0, n < 0 ? _nameBuf.Length : n).Trim();
    }

    void ApplyWatch(UiContext c, WatchSettings next)
    {
        Set(c, next);
        c.Backend.SetWatchPage(0);
        _selWidget = -1;
        _selCell = null;
    }

    // built-ins in one row, user presets below
    unsafe void DrawPresets(UiContext c, WatchSettings w)
    {
        if (!Widgets.BeginPanel(c, "##wpresets"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ПРЕСЕТЫ");
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, "Свой пресет сохраняет раскладку, сетку, кликабельность, размер, смещение и поворот на руке.");
        ImGui.PopFont();
        Widgets.Space(c, 0.25f);

        var btnW = c.IsDashboard ? 250f : 190f;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(avail - btnW - c.M.Gap);
        fixed (byte* p = _nameBuf)
            ImGui.InputTextWithHint("##pname", "Название нового пресета", p, (nuint)_nameBuf.Length, ImGuiInputTextFlags.None);
        ImGui.SameLine(0, c.M.Gap);
        var name = NameText();
        if (Widgets.BigButton(c, "Сохранить текущие", btnW, accent: true, enabled: name.Length > 0))
        {
            c.Backend.SaveWatchPreset(name);
            Array.Clear(_nameBuf);
        }
        Widgets.Space(c, 0.5f);

        // built-in cards
        var builtIns = WatchPresets.All;
        var cardW = (avail - c.M.Gap * (builtIns.Count - 1)) / builtIns.Count;
        var x0 = ImGui.GetCursorPosX();
        var y0 = ImGui.GetCursorPosY();
        for (var i = 0; i < builtIns.Count; i++)
        {
            var bp = builtIns[i];
            var x = x0 + i * (cardW + c.M.Gap);
            ImGui.PushID(bp.Id);
            ImGui.SetCursorPos(new Vector2(x, y0));
            Widgets.Bold(c, Widgets.Ellipsis(bp.Name, cardW));
            ImGui.SetCursorPos(new Vector2(x, y0 + c.M.FontSize + 2));
            Widgets.Small(c, bp.Id == w.PresetId ? "Текущий" : "Встроенный");
            ImGui.SetCursorPos(new Vector2(x, y0 + c.M.FontSize + c.M.SmallSize + c.M.Gap));
            if (Widgets.BigButton(c, "Применить", cardW, accent: bp.Id == w.PresetId)) ApplyWatch(c, WatchPresets.Apply(w, bp));
            ImGui.PopID();
        }
        Widgets.Space(c, 0.5f);

        var presets = c.State.WatchUserPresets;
        if (presets.Count == 0) Widgets.Small(c, "Своих пресетов пока нет");
        foreach (var p in presets)
        {
            ImGui.PushID(p.Name);
            var wdt = ImGui.GetContentRegionAvail().X;
            Widgets.Bold(c, Widgets.Ellipsis(p.Name, wdt));
            Widgets.Small(c, "Свой");
            var bw = (wdt - c.M.Gap * 2) / 3f;
            if (Widgets.BigButton(c, "Применить", bw, accent: true)) ApplyWatch(c, p.Watch);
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
        if (_catalogOpen)
        {
            DrawCatalog(c, w, page, widgets);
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
        if (Widgets.BigButton(c, "Добавить виджет", c.IsDashboard ? 260 : 200, accent: true)) _catalogOpen = true;
        ImGui.SameLine(0, c.M.Gap);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (c.M.RowH * 0.85f - c.M.SmallSize) / 2f);
        Widgets.Small(c, Widgets.Ellipsis(_selCell is { } cell ? $"в ячейку {cell.X + 1},{cell.Y + 1}" : "в свободное место", ImGui.GetContentRegionAvail().X));
        Widgets.Space(c, 0.5f);
        if (_selWidget >= 0) DrawTools(c, w, page, widgets);
        else
        {
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Пустая ячейка на сетке открывает каталог для этого места. Нажмите на виджет, чтобы передвинуть или настроить его.");
            ImGui.PopFont();
        }

        if (_note != null && c.Frame.Time < _noteUntil) Widgets.Note(c, c.T.Warn, _note);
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
                    // empty cell opens the catalog
                    _selCell = (x, y);
                    _selWidget = -1;
                    _catalogOpen = true;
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

        // sizes that fit the grid
        var sizes = new List<(string Name, int W, int H)> { ("1x1", 1, 1) };
        if (w.Cols >= 2) sizes.Add(("2x1", 2, 1));
        if (w.Cols >= 3) sizes.Add(("3x1", 3, 1));
        if (w.Cols >= 2 && w.Rows >= 2) sizes.Add(("2x2", 2, 2));
        if (w.Cols > 3) sizes.Add(("Ширина", w.Cols, 1));
        var sizeIdx = sizes.FindIndex(s => s.W == wd.W && s.H == wd.H);
        var pick = Widgets.Segmented(c, "size", sizes.Select(s => s.Name).ToList(), sizeIdx, 0, 5);
        if (pick >= 0)
        {
            var (_, nw, nh) = sizes[pick];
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

    // full-panel catalog: big tiles with live previews
    void DrawCatalog(UiContext c, WatchSettings w, int page, IReadOnlyList<WatchWidget> widgets)
    {
        var backW = c.IsDashboard ? 130f : 100f;
        var headY = ImGui.GetCursorPosY();
        Widgets.SectionLabel(c, "КАТАЛОГ ВИДЖЕТОВ");
        var target = _selCell is { } cell
            ? $"Куда: ячейка {cell.X + 1},{cell.Y + 1}, страница {page + 1}"
            : $"Куда: первое свободное место на странице {page + 1}";
        Widgets.Small(c, Widgets.Ellipsis(target, ImGui.GetContentRegionAvail().X - backW - c.M.Gap));
        var afterHead = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - backW, headY));
        if (Widgets.BigButton(c, "Назад", backW)) _catalogOpen = false;
        ImGui.SetCursorPosY(MathF.Max(afterHead, ImGui.GetCursorPosY()));
        if (_note != null && c.Frame.Time < _noteUntil) Widgets.Note(c, c.T.Warn, _note);
        Widgets.Space(c, 0.25f);

        Widgets.BeginColumn(c, "##catalog", 0, ImGui.GetContentRegionAvail().Y);
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = c.M.Gap;
        var cols = 2;
        var tileW = MathF.Floor((avail - gap * (cols - 1)) / cols);
        var tileH = MathF.Round(c.M.RowH * 2.9f);
        var pad = c.M.Gap * 0.75f;
        var dl = ImGui.GetWindowDrawList();
        var r = c.M.FontSize * 0.5f;
        WidgetGroup? group = null;
        var col = 0;
        foreach (var kind in WatchCatalog.All)
        {
            if (kind.Group != group)
            {
                if (col != 0) ImGui.NewLine();
                col = 0;
                group = kind.Group;
                Widgets.Space(c, 0.25f);
                Widgets.Small(c, group == WidgetGroup.Info ? "ИНФОРМАЦИЯ" : "КНОПКИ");
            }
            if (col != 0) ImGui.SameLine(0, gap);
            ImGui.PushID(kind.Type);
            var min = ImGui.GetCursorScreenPos();
            var max = min + new Vector2(tileW, tileH);
            var clicked = ImGui.InvisibleButton("##tile", max - min);
            var hovered = ImGui.IsItemHovered();
            var held = ImGui.IsItemActive();
            var fill = held ? UiTheme.Mix(c.T.Panel, c.T.Accent, 0.35f) : UiTheme.Mix(c.T.Panel, c.T.Text, hovered ? 0.1f : 0.04f);
            dl.AddRectFilled(min, max, Widgets.U32(fill), r);
            dl.AddRect(min, max, Widgets.U32(hovered ? c.T.Accent : c.T.PanelBorder), r, ImDrawFlags.None, hovered ? 2f : 1f);

            // live preview of the widget
            var title = WatchCatalog.Title(kind.Type, c.Backend.Actions);
            var textH = c.M.FontSize + c.M.SmallSize + 4;
            var prevW = tileW - pad * 2;
            var prevH = tileH - pad * 2 - textH - c.M.Gap * 0.5f;
            var pw = Math.Min(kind.DefaultW, w.Cols);
            var ph = Math.Min(kind.DefaultH, w.Rows);
            var pcell = MathF.Floor(MathF.Min(prevW / pw, prevH / ph));
            var porigin = new Vector2(min.X + (tileW - pcell * pw) / 2f, min.Y + pad);
            var frame = new WatchRenderer.Frame
            {
                Backend = c.Backend,
                State = c.State,
                T = c.T,
                Fonts = c.Fonts,
                Origin = porigin,
                Cell = pcell,
                Interactive = false,
                ShowAll = true,
                Time = c.Frame.Time,
            };
            _catalogPreview.Draw(frame, new[] { new WatchWidget(kind.Type, 0, 0, pw, ph) });

            var ty = max.Y - pad - textH;
            // add pill, title row right
            ImGui.PushFont(c.Fonts.Bold, c.M.SmallSize);
            var pill = "+ Добавить";
            var pm = ImGui.CalcTextSize(pill);
            var subY = ty + c.M.FontSize + 4;
            var pillMin = new Vector2(max.X - pad - pm.X - c.M.Gap, subY + (c.M.SmallSize - pm.Y - 4) / 2f);
            var pillMax = pillMin + new Vector2(pm.X + c.M.Gap, pm.Y + 4);
            dl.AddRectFilled(pillMin, pillMax, Widgets.U32(hovered ? c.T.Accent : UiTheme.Mix(c.T.Panel, c.T.Accent, 0.4f)), (pillMax.Y - pillMin.Y) / 2f);
            dl.AddText(pillMin + new Vector2(c.M.Gap * 0.5f, 2), Widgets.U32(hovered ? c.T.AccentText : c.T.Text), pill);
            ImGui.PopFont();

            ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
            dl.AddText(new Vector2(min.X + pad, ty), Widgets.U32(c.T.Text), Widgets.Ellipsis(title, prevW));
            ImGui.PopFont();
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            var sub = (kind.Group == WidgetGroup.Button ? "кнопка" : "информация") + $", {pw}x{ph}";
            dl.AddText(new Vector2(min.X + pad, subY), Widgets.U32(c.T.TextMuted), Widgets.Ellipsis(sub, pillMin.X - c.M.Gap * 0.75f - min.X - pad));
            ImGui.PopFont();
            ImGui.PopID();

            if (clicked)
            {
                AddWidget(c, w, page, widgets, kind);
                _catalogOpen = false;
            }
            col = (col + 1) % cols;
        }
        if (col != 0) ImGui.NewLine();
        Widgets.Space(c, 0.5f);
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
