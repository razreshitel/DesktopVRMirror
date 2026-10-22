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
    static readonly string[] Axes = { "X", "Y", "Z" };

    string? _selOverlay;
    SourceKind _pendingKind;
    string? _pendingSource;
    int _forceTab;

    public ActivePage()
    {
        // screenshots: DVRM_UI_SEL=<overlay id>, DVRM_UI_TAB=0..3
        _selOverlay = Environment.GetEnvironmentVariable("DVRM_UI_SEL");
        if (int.TryParse(Environment.GetEnvironmentVariable("DVRM_UI_TAB"), out var tab)) _forceTab = tab + 1;
    }

    ImGuiTabItemFlags TabFlags(int index) => _forceTab == index + 1 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;

    // select once the overlay for this source appears
    public void Select(SourceKind kind, string sourceId)
    {
        _pendingKind = kind;
        _pendingSource = sourceId;
        _selOverlay = null;
    }

    public void Draw(UiContext c, Action goAdd)
    {
        var s = c.State;
        var headTop = ImGui.GetCursorScreenPos();
        var headW = ImGui.GetContentRegionAvail().X;
        Widgets.Heading(c, "Активные");
        var afterHead = ImGui.GetCursorScreenPos();
        var recenter = c.Backend.Actions.Get(ActionIds.Recenter);
        var btnW = c.IsDashboard ? 220f : 170f;
        ImGui.SetCursorScreenPos(new Vector2(headTop.X + headW - btnW, headTop.Y));
        if (Widgets.BigButton(c, "Перецентровать", btnW, enabled: recenter != null)) recenter?.Invoke();
        ImGui.SetCursorScreenPos(afterHead);
        Widgets.Space(c, 0.5f);

        DrawGlobal(c);
        Widgets.Space(c);

        var ov = Resolve(s);

        var avail = ImGui.GetContentRegionAvail();
        var listW = MathF.Round(MathF.Max(avail.X * 0.4f, c.IsDashboard ? 380 : 300));
        var right = avail.X - listW - c.M.Gap;

        Widgets.BeginColumn(c, "##ovlist", listW, avail.Y);
        DrawList(c, goAdd);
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
            var third = (avail - c.M.Gap * 2) / 3f;
            var rowH = c.M.RowH;
            ActionToggle(c, "##lockAll", ActionIds.ToggleAllLocked, "Заблокировать все", "Окна нельзя двигать", s.AllLocked, third, rowH);
            ImGui.SameLine(0, c.M.Gap);
            ActionToggle(c, "##clickAll", ActionIds.ToggleAllClickThrough, "Клик сквозь все", "Лазер проходит сквозь окна", s.AllClickThrough, third, rowH);
            ImGui.SameLine(0, c.M.Gap);
            ActionToggle(c, "##grid", ActionIds.ToggleGridView, "Все окна (сетка)", "Все окна перед собой", s.GridView, third, rowH);

            ActionToggle(c, "##interact", ActionIds.ToggleInteract, "Режим взаимодействия", "Лазеры и клики по окнам", s.Input.InteractMode, third, rowH);
            ImGui.SameLine(0, c.M.Gap);
            var o = s.Input.Options;
            var block = o.BlockGameWhenPointing;
            ImGui.BeginGroup();
            if (Widgets.ToggleRow(c, "##blockGame", "Лазер останавливается на окнах", ref block,
                    "Выключено: курок и стик работают одновременно в окне и в игре", true, third * 2 + c.M.Gap, rowH))
                c.Backend.SetInputOptions(o with { BlockGameWhenPointing = block });
            ImGui.EndGroup();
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

    void DrawList(UiContext c, Action goAdd)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##listpanel", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "В VR");
        var mons = s.Overlays.Count(o => o.Source == SourceKind.Monitor);
        var wins = s.Overlays.Count - mons;
        Widgets.Small(c, s.Overlays.Count == 0 ? "Пока ничего нет" : $"Мониторов: {mons}, окон: {wins}");
        Widgets.Space(c, 0.5f);

        var rowH = Widgets.RowHeight(c);
        foreach (var o in s.Overlays)
        {
            ImGui.PushID(o.Id);
            var avail = ImGui.GetContentRegionAvail().X;
            if (Widgets.RowBegin(c, _selOverlay == o.Id, true, rowH, out var start, out var after)) _selOverlay = o.Id;
            string? badge = null;
            Vector4? badgeCol = null;
            if (!o.SourceAvailable)
            {
                badge = "закрыто";
                badgeCol = c.T.Warn;
            }
            else if (!o.Visible)
            {
                badge = "скрыт";
                badgeCol = c.T.TextMuted;
            }
            Widgets.RowText(c, start, rowH, avail - c.M.Gap * 2, o.Title, o.SourceAvailable, Describe(o), null, badge, badgeCol);
            Widgets.EndOverlap(after);
            ImGui.PopID();
        }

        Widgets.Space(c, 0.5f);
        if (Widgets.BigButton(c, "Добавить", c.IsDashboard ? 220 : 170, accent: true)) goAdd();
        Widgets.EndPanel();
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
        var closeW = c.IsDashboard ? 150f : 110f;
        var isMon = ov.Source == SourceKind.Monitor;

        var top = ImGui.GetCursorScreenPos();
        ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
        var title = Widgets.Ellipsis(ov.Title, avail - closeW - c.M.Gap);
        ImGui.PopFont();
        Widgets.Bold(c, title);
        var kind = isMon ? "Монитор" : "Окно";
        var fps = ov.CaptureFps > 0 ? $"захват {ov.CaptureFps:0} FPS" : "захват остановлен";
        var info = $"{kind} {ov.SourceWidth} x {ov.SourceHeight}, {fps}, якорь: {AnchorNames[(int)ov.Anchor].ToLowerInvariant()}" + (ov.Visible ? "" : ", скрыт");
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        info = Widgets.Ellipsis(info, avail - closeW - c.M.Gap);
        ImGui.PopFont();
        Widgets.Small(c, info);
        var afterHead = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(top.X + avail - closeW, top.Y));
        if (Widgets.BigButton(c, isMon ? "Выключить" : "Закрыть", closeW, danger: true))
        {
            c.Backend.RemoveOverlay(ov.Id);
            Select(ov.Source, ov.SourceId);
        }
        ImGui.SetCursorScreenPos(afterHead);

        if (!ov.SourceAvailable)
            Widgets.Note(c, c.T.Warn, isMon ? "Монитор отключён, оверлей ждёт его возвращения." : "Окно закрыто, ждёт повторного открытия.");
        if (ov.Anchor == AnchorKind.LeftHand && !s.Controllers.Left)
            Widgets.Note(c, c.T.Warn, "Левый контроллер не найден: оверлей скрыт, пока контроллер выключен.");
        if (ov.Anchor == AnchorKind.RightHand && !s.Controllers.Right)
            Widgets.Note(c, c.T.Warn, "Правый контроллер не найден: оверлей скрыт, пока контроллер выключен.");
        Widgets.Space(c, 0.5f);

        if (ImGui.BeginTabBar("##tabs", ImGuiTabBarFlags.NoTooltip))
        {
            if (ImGui.BeginTabItem("Вид", TabFlags(0)))
            {
                Widgets.Space(c, 0.5f);
                DrawLook(c, ov);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Якорь", TabFlags(1)))
            {
                Widgets.Space(c, 0.5f);
                DrawAnchor(c, ov);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Смещение", TabFlags(2)))
            {
                Widgets.Space(c, 0.5f);
                DrawOffset(c, ov);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Захват", TabFlags(3)))
            {
                Widgets.Space(c, 0.5f);
                DrawCapture(c, ov);
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
            _forceTab = 0;
        }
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

        Widgets.Section(c, "ОБРЕЗКА");
        DrawCrop(c, ov);
    }

    static void DrawAnchor(UiContext c, OverlayView ov)
    {
        var pl = ov.Placement;
        var hand = IsHand(ov.Anchor);
        var half = (ImGui.GetContentRegionAvail().X - c.M.Gap) / 2f;

        Widgets.SectionLabel(c, "ЯКОРЬ");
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
            Widgets.MutedWrapped(c, "Окно следует за головой. Смещение задаётся на вкладке Смещение.");
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Снять в мир", half)) c.Backend.DetachToWorld(ov.Id);
        }
        else
        {
            Widgets.Space(c, 0.5f);
            Widgets.MutedWrapped(c, "Окно висит в мире. Его можно схватить контроллером (grip) или задать положение на вкладке Смещение.");
        }
    }

    static void DrawOffset(UiContext c, OverlayView ov)
    {
        var pl = ov.Placement;
        var max = ov.Anchor switch
        {
            AnchorKind.Head => Limits.HeadOffsetMax,
            AnchorKind.World => Limits.WorldOffsetMax,
            _ => Limits.HandOffsetMax,
        };
        var fmt = max <= 1f ? "%.2f м" : "%.1f м";
        var avail = ImGui.GetContentRegionAvail().X;
        var half = (avail - c.M.Gap) / 2f;
        var x0 = ImGui.GetCursorPosX();
        var x1 = x0 + half + c.M.Gap;
        var labelW = c.M.FontSize * 1.6f;

        var y = ImGui.GetCursorPosY();
        Widgets.SectionLabel(c, "СМЕЩЕНИЕ, М");
        ImGui.SetCursorPos(new Vector2(x1, y));
        Widgets.SectionLabel(c, "ПОВОРОТ, ГРАДУСЫ");

        var pos = pl.Position;
        var rot = pl.RotationDeg;
        var posChanged = false;
        var rotChanged = false;
        for (var i = 0; i < 3; i++)
        {
            var pv = pos[i];
            var rv = rot[i];
            var rowY = ImGui.GetCursorPosY();
            if (Widgets.SliderCell("##p" + i, Axes[i], ref pv, -max, max, fmt, x0, half, labelW))
            {
                pos[i] = pv;
                posChanged = true;
            }
            ImGui.SetCursorPosY(rowY);
            if (Widgets.SliderCell("##r" + i, Axes[i], ref rv, -180f, 180f, "%.0f", x1, half, labelW))
            {
                rot[i] = rv;
                rotChanged = true;
            }
        }
        if (posChanged) c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Position: pos));
        if (rotChanged) c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, RotationDeg: rot));

        if (IsHand(ov.Anchor) && pl.Preset != HandPreset.Custom)
            Widgets.Small(c, "Поверх пресета. Сдвиг ползунка переключает пресет на \"Свой\".");

        Widgets.Space(c, 0.5f);
        if (Widgets.BigButton(c, "Сбросить позицию", half)) c.Backend.ResetPosition(ov.Id);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Повернуть к себе", half)) c.Backend.FaceMe(ov.Id);
    }

    static void DrawCapture(UiContext c, OverlayView ov)
    {
        var cursor = ov.Cursor;
        if (Widgets.ToggleRow(c, "##cursor", "Показывать курсор", ref cursor, "Курсор мыши виден на оверлее"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Cursor: cursor));

        Widgets.Section(c, "ЛАЗЕР");
        var locked = ov.Locked;
        if (Widgets.ToggleRow(c, "##locked", "Заблокировать", ref locked, "Нельзя схватить, двигать и масштабировать"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, Locked: locked));

        var ct = ov.ClickThrough;
        if (Widgets.ToggleRow(c, "##clickthrough", "Клик сквозь", ref ct, "Лазер проходит сквозь окно в игру"))
            c.Backend.UpdateOverlay(new OverlayPatch(ov.Id, ClickThrough: ct));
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
