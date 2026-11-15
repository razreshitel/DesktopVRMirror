using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// active overlays list + selected overlay settings
public sealed class ActivePage
{
    const float CropMax = 0.9f;
    const float CropMinSpan = 0.05f;

    static readonly string[] AnchorNames = { "Мир", "Голова", "Левая рука", "Правая рука" };
    static readonly string[] PresetNames = { "Свой", "Часы", "Предплечье", "Над ладонью" };

    string? _selOverlay;
    bool _envThrough;
    SourceKind _pendingKind;
    string? _pendingSource;

    public ActivePage()
    {
        // screenshots: DVRM_UI_SEL=<overlay id>
        _selOverlay = Environment.GetEnvironmentVariable("DVRM_UI_SEL");
    }

    // select once the overlay for this source appears
    public void Select(SourceKind kind, string sourceId)
    {
        _pendingKind = kind;
        _pendingSource = sourceId;
        _selOverlay = null;
    }

    // elevated helper, right of the heading
    static void DrawAdminButton(UiContext c, Vector2 rightTop)
    {
        var e = c.State.Elevated;
        // screenshots: DVRM_UI_ELEVATED=error|pending
        var env = Environment.GetEnvironmentVariable("DVRM_UI_ELEVATED");
        if (env == "error") e = new ElevatedStatus(false, "UAC отклонён");
        else if (env == "pending") e = new ElevatedStatus(false, null) { Pending = true };
        var pending = e.Pending && !e.Running;
        var failed = !pending && !e.Running && !string.IsNullOrEmpty(e.LastResult) && e.LastResult != "ok";
        var w = c.IsDashboard ? (pending ? 370f : 300f) : (pending ? 300f : 240f);
        ImGui.SetCursorScreenPos(new Vector2(rightTop.X - w, rightTop.Y));
        var label = pending ? "Ждёт подтверждения UAC..." : e.Running ? "Администратор: включён" : "Режим администратора";
        var tip = e.Running
            ? "Ввод в окна от администратора работает до выхода из программы"
            : failed
                ? "Не удалось: " + e.LastResult + ". Нажмите, чтобы попробовать снова"
                : "Ввод в окна от администратора (диспетчер задач, установщики). Windows спросит разрешение один раз за сессию";
        if (IconButtons.ShieldButton(c, "##admin", label, w, e.Running, failed, tip, pending) && !e.Running && !pending) c.Backend.StartElevatedHelper();
        if (failed)
        {
            // error text left of the button
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            var msg = Widgets.Ellipsis("Не удалось: " + e.LastResult, c.IsDashboard ? 260f : 200f);
            var tm = ImGui.CalcTextSize(msg);
            ImGui.GetWindowDrawList().AddText(new Vector2(rightTop.X - w - c.M.Gap - tm.X, rightTop.Y + (c.M.RowH * 0.85f - tm.Y) / 2f), Widgets.U32(c.T.Bad), msg);
            ImGui.PopFont();
        }
    }

    bool _envElevated;

    public void Draw(UiContext c, Action goAdd, Action goWatch)
    {
        if (!_envElevated)
        {
            // screenshots: DVRM_UI_ELEVATED=on
            _envElevated = true;
            if (Environment.GetEnvironmentVariable("DVRM_UI_ELEVATED") == "on") c.Backend.StartElevatedHelper();
        }
        var s = c.State;
        var headTop = ImGui.GetCursorScreenPos();
        var headW = ImGui.GetContentRegionAvail().X;
        Widgets.Heading(c, "Активные");
        var afterHead = ImGui.GetCursorScreenPos();
        var recenter = c.Backend.Actions.Get(ActionIds.Recenter);
        var btnW = c.IsDashboard ? 220f : 170f;
        ImGui.SetCursorScreenPos(new Vector2(headTop.X + headW - btnW, headTop.Y));
        if (Widgets.BigButton(c, "Перецентровать", btnW, enabled: recenter != null)) recenter?.Invoke();
        DrawAdminButton(c, new Vector2(headTop.X + headW - btnW - c.M.Gap, headTop.Y));
        ImGui.SetCursorScreenPos(afterHead);
        Widgets.Space(c, 0.5f);

        DrawGlobal(c);
        Widgets.Space(c);

        var ov = Resolve(s);

        var avail = ImGui.GetContentRegionAvail();
        var listW = MathF.Round(MathF.Max(avail.X * 0.4f, c.IsDashboard ? 380 : 300));
        var right = avail.X - listW - c.M.Gap;

        Widgets.BeginColumn(c, "##ovlist", listW, avail.Y);
        DrawList(c, goAdd, goWatch);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##ovsettings", right, avail.Y);
        if (Widgets.BeginPanel(c, "##settings", 0, ImGui.GetContentRegionAvail().Y))
        {
            if (ov != null) DrawOverlay(c, ov);
            else DrawNoOverlay(c, goAdd);
        }
        Widgets.EndPanel();
        Widgets.EndColumn();
    }

    OverlayView? Resolve(AppState s)
    {
        OverlayView? ov = null;
        if (_pendingSource != null)
        {
            ov = s.Overlays.FirstOrDefault(o => o.Source == _pendingKind && o.SourceId == _pendingSource);
            if (ov != null) _pendingSource = null;
        }
        if (ov == null && _selOverlay != null) ov = s.Overlays.FirstOrDefault(o => o.Id == _selOverlay);
        ov ??= s.Overlays.FirstOrDefault();
        _selOverlay = ov?.Id;
        return ov;
    }

    // 3 + 2 grid of global controls
    void DrawGlobal(UiContext c)
    {
        var s = c.State;
        if (Widgets.BeginPanel(c, "##global"))
        {
            var avail = ImGui.GetContentRegionAvail().X;
            var half = (avail - c.M.Gap) / 2f;
            var rowH = c.M.RowH;
            ActionToggle(c, "##clickAll", ActionIds.ToggleAllClickThrough, "Ввод только в игру", "Лазер проходит сквозь окна", s.AllClickThrough, half, rowH);
            ImGui.SameLine(0, c.M.Gap);
            ActionToggle(c, "##grid", ActionIds.ToggleGridView, "Все окна (сетка)", "Все окна перед собой", s.GridView, half, rowH);

            var o = s.Input.Options;
            var block = o.BlockGameWhenPointing;
            if (Widgets.ToggleRow(c, "##blockGame", "Ввод только в окна", ref block,
                    "Игра не получает ввод, пока лазер на окне", true, half, rowH))
                c.Backend.SetInputOptions(o with { BlockGameWhenPointing = block });
        }
        Widgets.EndPanel();
    }

    static void ActionToggle(UiContext c, string id, string actionId, string label, string sub, bool fallback, float width, float rowH)
    {
        var action = c.Backend.Actions.Get(actionId);
        var on = action?.IsActive?.Invoke() ?? fallback;
        ImGui.BeginGroup();
        if (Widgets.ToggleRow(c, id, label, ref on, sub, action != null, width, rowH)) action?.Invoke();
        ImGui.EndGroup();
    }

    static string Describe(OverlayView o)
    {
        var kind = o.Source == SourceKind.Monitor ? "Монитор" : "Окно";
        var anchor = AnchorNames[(int)o.Anchor].ToLowerInvariant();
        return $"{kind} {o.SourceWidth} x {o.SourceHeight}, {anchor}";
    }

    void DrawList(UiContext c, Action goAdd, Action goWatch)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##listpanel", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        var rowH = Widgets.RowHeight(c);
        DrawWatchRow(c, rowH, goWatch);
        if (s.Overlays.Count == 0) Widgets.Small(c, "Пока ничего нет");

        var items = OrderedForDrag(s.Overlays);
        var step = rowH * 0.5f + ImGui.GetStyle().ItemSpacing.Y;
        foreach (var o in items)
        {
            ImGui.PushID(o.Id);
            var avail = ImGui.GetContentRegionAvail().X;
            if (Widgets.RowBegin(c, _selOverlay == o.Id || _dragId == o.Id, true, rowH, out var start, out var after)) _selOverlay = o.Id;
            DragRow(o.Id, items, step);
            string? badge = null;
            Vector4? badgeCol = null;
            if (!o.SourceAvailable)
            {
                badge = "закрыто";
                badgeCol = c.T.Warn;
            }
            else if (o.Hidden)
            {
                badge = "скрыт";
                badgeCol = c.T.TextMuted;
            }
            else if (!o.Visible)
            {
                badge = "не виден";
                badgeCol = c.T.TextMuted;
            }
            Widgets.RowText(c, start, rowH, avail - c.M.Gap * 2, o.Title, o.SourceAvailable, Describe(o), null, badge, badgeCol);
            Widgets.EndOverlap(after);
            ImGui.PopID();
        }
        if (_dragId != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            c.Backend.SetOverlayListOrder(_dragOrder!);
            _dragId = null;
            _settleUntil = Environment.TickCount64 + 1000;
        }

        Widgets.Space(c, 0.5f);
        if (Widgets.BigButton(c, "Добавить", c.IsDashboard ? 220 : 170, accent: true)) goAdd();
        Widgets.EndPanel();
    }

    string? _dragId;
    List<string>? _dragOrder;
    long _settleUntil;

    // local order until backend catches up
    List<OverlayView> OrderedForDrag(IReadOnlyList<OverlayView> list)
    {
        if (_dragOrder == null) return list.ToList();
        if (_dragId == null && (Environment.TickCount64 > _settleUntil || list.Select(o => o.Id).SequenceEqual(_dragOrder)))
        {
            _dragOrder = null;
            return list.ToList();
        }
        var order = _dragOrder;
        return list.OrderBy(o => order.IndexOf(o.Id) is var i && i >= 0 ? i : int.MaxValue).ToList();
    }

    // held row follows the cursor
    void DragRow(string id, List<OverlayView> items, float step)
    {
        if (!ImGui.IsItemActive()) return;
        if (_dragId == null && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            _dragId = id;
            _dragOrder = items.Select(o => o.Id).ToList();
        }
        if (_dragId != id || _dragOrder == null) return;
        var y = ImGui.GetIO().MousePos.Y;
        var at = _dragOrder.IndexOf(id);
        var to = y < ImGui.GetItemRectMin().Y - step ? at - 1 : y > ImGui.GetItemRectMax().Y + step ? at + 1 : at;
        if (at < 0 || to == at || to < 0 || to >= _dragOrder.Count) return;
        (_dragOrder[at], _dragOrder[to]) = (_dragOrder[to], _dragOrder[at]);
    }

    // link to watch tab
    static void DrawWatchRow(UiContext c, float rowH, Action goWatch)
    {
        var w = c.State.Watch;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.PushID("##watchrow");
        if (Widgets.RowBegin(c, false, true, rowH, out var start, out var after)) goWatch();
        var hand = w.Hand == AnchorKind.RightHand ? "правая рука" : "левая рука";
        string? badge = w.Enabled ? null : "выкл";
        Widgets.RowText(c, start, rowH, avail - c.M.Gap * 2, "Часы", w.Enabled, $"{hand}, {w.Cols} x {w.Rows}, настройка во вкладке Часы", null, badge, c.T.TextMuted);
        Widgets.EndOverlap(after);
        ImGui.PopID();
    }

    static void DrawNoOverlay(UiContext c, Action goAdd)
    {
        Widgets.Bold(c, "В VR пока ничего нет");
        Widgets.Space(c, 0.5f);
        Widgets.MutedWrapped(c, "Добавьте монитор или окно, и оно появится перед вами. Потом здесь настраиваются вид, якорь и положение.");
        Widgets.Space(c);
        if (Widgets.BigButton(c, "Добавить", c.IsDashboard ? 320 : 240, accent: true)) goAdd();
    }

    static bool IsHand(AnchorKind a) => a is AnchorKind.LeftHand or AnchorKind.RightHand;

    void DrawOverlay(UiContext c, OverlayView ov)
    {
        var s = c.State;
        var avail = ImGui.GetContentRegionAvail().X;
        var isMon = ov.Source == SourceKind.Monitor;

        ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
        var title = Widgets.Ellipsis(ov.Title, avail);
        ImGui.PopFont();
        Widgets.Bold(c, title);
        var kind = isMon ? "Монитор" : "Окно";
        var fps = ov.CaptureFps > 0 ? $"захват {ov.CaptureFps:0} FPS" : "захват остановлен";
        var state = ov.Hidden ? ", скрыт" : ov.Visible ? "" : ", не виден";
        var info = $"{kind} {ov.SourceWidth} x {ov.SourceHeight}, {fps}, якорь: {AnchorNames[(int)ov.Anchor].ToLowerInvariant()}" + state;
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        info = Widgets.Ellipsis(info, avail);
        ImGui.PopFont();
        Widgets.Small(c, info);
        Widgets.Space(c, 0.25f);

        // header toggles
        if (!_envThrough && Environment.GetEnvironmentVariable("DVRM_UI_THROUGH") == "1")
        {
            // screenshots: click-through on
            _envThrough = true;
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, ClickThrough: true));
        }
        var gap = c.M.Gap * 0.5f;
        if (IconButtons.Draw(c, "##hidden", ov.Hidden ? UiIcon.EyeOff : UiIcon.Eye, ov.Hidden ? "Показать" : "Скрыть", ov.Hidden))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Hidden: !ov.Hidden));
        ImGui.SameLine(0, gap);
        if (IconButtons.Draw(c, "##through", UiIcon.ClickThrough, "Сквозь", ov.ClickThrough, softActive: true, tooltip: "Клики сквозь окно"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, ClickThrough: !ov.ClickThrough));
        ImGui.SameLine(0, gap);
        if (IconButtons.Draw(c, "##locked", ov.Locked ? UiIcon.Lock : UiIcon.Unlock, "Замок", ov.Locked))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Locked: !ov.Locked));
        var delW = IconButtons.Width(c, "Удалить");
        ImGui.SameLine(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - delW);
        if (IconButtons.Draw(c, "##remove", UiIcon.Trash, "Удалить", false, danger: true))
        {
            c.Backend.RemoveOverlay(ov.Id);
            Select(ov.Source, ov.SourceId);
        }
        Widgets.Space(c, 0.25f);

        if (!ov.SourceAvailable)
            Widgets.Note(c, c.T.Warn, isMon ? "Монитор отключён, оверлей ждёт его возвращения." : "Окно закрыто, ждёт повторного открытия.");
        if (ov.Anchor == AnchorKind.LeftHand && !s.Controllers.Left)
            Widgets.Note(c, c.T.Warn, "Левый контроллер не найден: оверлей скрыт, пока контроллер выключен.");
        if (ov.Anchor == AnchorKind.RightHand && !s.Controllers.Right)
            Widgets.Note(c, c.T.Warn, "Правый контроллер не найден: оверлей скрыт, пока контроллер выключен.");

        Widgets.Section(c, "ВИД");
        DrawLook(c, ov);
        Widgets.Space(c, 0.5f);
        DrawAnchor(c, ov);
    }

    static void DrawLook(UiContext c, OverlayView ov)
    {
        var w = ov.WidthMeters;
        if (Widgets.SliderRow(c, "##width", "Ширина", ref w, Limits.WidthMin, Limits.WidthMax, "%.2f м"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, WidthMeters: w));

        var a = ov.Alpha * 100f;
        if (Widgets.SliderRow(c, "##alpha", "Непрозрачность", ref a, Limits.AlphaMin * 100f, Limits.AlphaMax * 100f, "%.0f %%"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Alpha: a / 100f));

        var cv = ov.Curvature * 100f;
        if (Widgets.SliderRow(c, "##curve", "Изгиб", ref cv, Limits.CurvatureMin * 100f, Limits.CurvatureMax * 100f, "%.0f %%"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Curvature: cv / 100f));

        var gaze = ov.GazeFade;
        if (Widgets.ToggleRow(c, "##gaze", "Затухать, когда не смотрю", ref gaze, "Окно бледнеет, пока взгляд в стороне", true, 0, c.M.RowH * 0.9f))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, GazeFade: gaze));
        if (gaze)
        {
            var gm = ov.GazeFadeMin * 100f;
            if (Widgets.SliderRow(c, "##gazeMin", "Мин. видимость", ref gm, 0f, 90f, "%.0f %%"))
                c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, GazeFadeMin: gm / 100f));
        }

        Widgets.Section(c, "ОБРЕЗКА");
        DrawCrop(c, ov);
    }

    static void DrawAnchor(UiContext c, OverlayView ov)
    {
        var pl = ov.Placement;
        var hand = IsHand(ov.Anchor);
        var half = (ImGui.GetContentRegionAvail().X - c.M.Gap) / 2f;

        Widgets.Section(c, "ЯКОРЬ");
        var a = Widgets.Segmented(c, "anchor", AnchorNames, (int)ov.Anchor);
        if (a >= 0 && a != (int)ov.Anchor) c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Anchor: (AnchorKind)a));

        if (hand)
        {
            Widgets.Section(c, "ПРЕСЕТ НА РУКЕ");
            var p = Widgets.Segmented(c, "preset", PresetNames, (int)pl.Preset);
            if (p >= 0 && p != (int)pl.Preset) c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Preset: (HandPreset)p));

            Widgets.Space(c, 0.5f);
            var wrist = pl.WristTurnOnly;
            if (Widgets.ToggleRow(c, "##wrist", "Только при повороте запястья", ref wrist, "Окно видно, когда запястье повёрнуто к лицу"))
                c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, WristTurnOnly: wrist));
            if (wrist)
            {
                var ang = pl.WristAngleDeg;
                if (Widgets.SliderRow(c, "##wristAngle", "Угол показа", ref ang, Limits.WristAngleMin, Limits.WristAngleMax, "%.0f град."))
                    c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, WristAngleDeg: ang));
            }

            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "На другую руку", half)) c.Backend.SwapHand(ov.Id);
            ImGui.SameLine(0, c.M.Gap);
            if (Widgets.BigButton(c, "Снять в мир", half)) c.Backend.DetachToWorld(ov.Id);
        }
        else if (ov.Anchor == AnchorKind.Head)
        {
            Widgets.Space(c, 0.5f);
            Widgets.MutedWrapped(c, "Окно следует за головой. Положение задаётся захватом (grip).");
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Снять в мир", half)) c.Backend.DetachToWorld(ov.Id);
        }
        else
        {
            Widgets.Space(c, 0.5f);
            Widgets.MutedWrapped(c, "Окно висит в мире. Его можно схватить контроллером (grip) и передвинуть.");
        }

        Widgets.Space(c, 0.5f);
        if (Widgets.BigButton(c, "Сбросить позицию", half)) c.Backend.ResetPosition(ov.Id);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Повернуть к себе", half)) c.Backend.FaceMe(ov.Id);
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
        var x0 = ImGui.GetCursorPosX();
        var x1 = x0 + half + c.M.Gap;

        var y = ImGui.GetCursorPosY();
        changed |= CropSlider("##cl", "Слева", ref left, right, x0, half, labelW);
        ImGui.SetCursorPosY(y);
        changed |= CropSlider("##cr", "Справа", ref right, left, x1, half, labelW);
        y = ImGui.GetCursorPosY();
        changed |= CropSlider("##ct", "Сверху", ref top, bottom, x0, half, labelW);
        ImGui.SetCursorPosY(y);
        changed |= CropSlider("##cb", "Снизу", ref bottom, top, x1, half, labelW);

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

        if (crop != CropRect.Full)
        {
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Сбросить обрезку", c.IsDashboard ? 300 : 220))
                c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Crop: CropRect.Full));
        }
    }

    static bool CropSlider(string id, string label, ref float v, float opposite, float x, float width, float labelW)
    {
        var max = MathF.Max(0f, MathF.Min(CropMax * 100f, 100f - opposite - CropMinSpan * 100f));
        return Widgets.SliderCell(id, label, ref v, 0f, max, "%.0f %%", x, width, labelW);
    }
}
