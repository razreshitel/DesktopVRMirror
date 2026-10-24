using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// laser and input options
public sealed class InputPage
{
    static readonly string[] LaserModes = { "Двойной клик стика", "Всегда при наведении" };
    static readonly string[] PoseNames = { "Кончик (tip)", "Контроллер (raw)", "Прицел (aim)" };

    static readonly (string Key, string What)[] Help =
    {
        ("Курок", "клик"),
        ("A / X", "правая кнопка"),
        ("B / Y", "средняя кнопка"),
        ("Стик", "прокрутка"),
        ("Grip", "схватить окно"),
        ("Grip + стик", "дальше / ближе"),
        ("Grip + курок + стик", "размер"),
        ("Двойной клик стика", "лазеры вкл / выкл"),
        ("Стик 1 с", "клик сквозь все окна"),
    };

    bool _hooked;

    public void Draw(UiContext c)
    {
        if (!_hooked)
        {
            // screenshot hook
            _hooked = true;
            if (Environment.GetEnvironmentVariable("DVRM_UI_LASER") == "dbl")
                Set(c, c.State.Input.Options with { LaserMode = LaserMode.DoubleClick });
            if (Environment.GetEnvironmentVariable("DVRM_UI_GAZE") == "on")
                Set(c, c.State.Input.Options with { GazeOnly = true });
        }
        Widgets.Heading(c, "Ввод");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.56f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##inleft", leftW, avail.Y);
        DrawLaser(c);
        Widgets.Space(c);
        DrawBehaviour(c);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##inright", rightW, avail.Y);
        DrawStatus(c);
        Widgets.Space(c);
        DrawHelp(c);
        Widgets.Space(c);
        DrawElevatedNote(c);
        Widgets.EndColumn();
    }

    // admin helper lives in the Active page header
    static void DrawElevatedNote(UiContext c)
    {
        var e = c.State.Elevated;
        if (!Widgets.BeginPanel(c, "##elevated"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ОКНА АДМИНИСТРАТОРА");
        // screenshots: DVRM_UI_ELEVATED=pending
        if (Environment.GetEnvironmentVariable("DVRM_UI_ELEVATED") == "pending") e = new ElevatedStatus(false, null) { Pending = true };
        var pending = e.Pending && !e.Running;
        var failed = !pending && !e.Running && !string.IsNullOrEmpty(e.LastResult) && e.LastResult != "ok";
        Widgets.Dot(c, e.Running ? c.T.Good : pending ? c.T.Warn : failed ? c.T.Bad : c.T.TextMuted);
        if (e.Running) Widgets.Colored(c.T.Good, "Режим администратора включён");
        else if (pending) Widgets.Colored(c.T.Warn, "Ждёт подтверждения UAC...");
        else if (failed) Widgets.Colored(c.T.Bad, e.LastResult!);
        else Widgets.Muted(c, "Выключен");
        var o = c.State.Input.Options;
        var auto = o.ElevatedOnStart;
        if (Widgets.ToggleRow(c, "##elevauto", "Включать при запуске", ref auto, null, true, 0, c.M.RowH * 0.7f))
            Set(c, o with { ElevatedOnStart = auto });
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, "Включается кнопкой \"Режим администратора\" на странице Активные или сам при запуске (тогда Windows спрашивает разрешение при каждом запуске): ввод в окна от администратора (диспетчер задач, установщики, виртуальные машины). Без него клик по такому окну не отправляется, а отпускание кнопки над ним уходит в точку нажатия, чтобы мышь не залипла.");
        ImGui.PopFont();
        Widgets.EndPanel();
    }

    static void Set(UiContext c, InputOptions o) => c.Backend.SetInputOptions(o);

    static void DrawLaser(UiContext c)
    {
        var o = c.State.Input.Options;
        if (Widgets.BeginPanel(c, "##laser"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(c.M.ItemSpacing.X, c.M.Gap * 0.6f));
            Widgets.Section(c, "ЛАЗЕР");
            var m = Widgets.Segmented(c, "mode", LaserModes, (int)o.LaserMode);
            if (m >= 0) Set(c, o with { LaserMode = (LaserMode)m });
            if (o.LaserMode == LaserMode.DoubleClick)
            {
                // only meaningful in double-click mode
                var action = c.Backend.Actions.Get(ActionIds.ToggleInteract);
                var on = action?.IsActive?.Invoke() ?? c.State.Input.InteractMode;
                if (Widgets.ToggleRow(c, "##interact", "Режим взаимодействия", ref on, "Включает и выключает лазеры, то же делает двойной клик по стику", action != null, 0, c.M.RowH))
                    action?.Invoke();
            }

            Widgets.Space(c, 0.5f);
            var p = Widgets.Segmented(c, "pose", PoseNames, (int)o.PointerPose);
            if (p >= 0) Set(c, o with { PointerPose = (PointerPose)p });
            Widgets.Space(c, 0.5f);
            var fp = ImGui.GetStyle().FramePadding;
            var resetH = c.M.SmallSize + fp.Y * 2;
            var resetW = c.IsDashboard ? 110f : 84f;
            var rowY = ImGui.GetCursorPosY();
            ImGui.SetCursorPosY(rowY + (resetH - c.M.SmallSize) / 2f);
            Widgets.Small(c, "Направление луча");
            ImGui.SameLine(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - resetW);
            ImGui.SetCursorPosY(rowY);
            var isZero = o.PointerPitchDeg == 0f && o.PointerYawDeg == 0f;
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            if (!isZero) ImGui.PushStyleColor(ImGuiCol.Text, c.T.Accent);
            if (ImGui.Button("Сброс", new Vector2(resetW, resetH)) && !isZero) Set(c, o with { PointerPitchDeg = 0f, PointerYawDeg = 0f });
            if (!isZero) ImGui.PopStyleColor();
            ImGui.PopFont();

            const string pitchLabel = "Наклон вверх/вниз";
            const string yawLabel = "Поворот влево/вправо";
            ImGui.PushFont(c.Fonts.Regular, c.M.FontSize);
            var labelW = MathF.Max(ImGui.CalcTextSize(pitchLabel).X, ImGui.CalcTextSize(yawLabel).X) + c.M.Gap;
            ImGui.PopFont();
            var pitch = o.PointerPitchDeg;
            if (Widgets.StepSliderRow(c, "##pitch", pitchLabel, ref pitch, -45f, 45f, 0.5f, "%.1f град.", labelW))
                Set(c, o with { PointerPitchDeg = pitch });
            var yaw = o.PointerYawDeg;
            if (Widgets.StepSliderRow(c, "##yaw", yawLabel, ref yaw, -45f, 45f, 0.5f, "%.1f град.", labelW))
                Set(c, o with { PointerYawDeg = yaw });

            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            ImGui.PushStyleColor(ImGuiCol.Text, c.T.TextMuted);
            ImGui.TextWrapped("Наведи свой лазер и лазер VRChat на одну точку и подгони обе оси");
            ImGui.PopStyleColor();
            ImGui.PopFont();
            ImGui.PopStyleVar();
        }
        Widgets.EndPanel();
    }

    static void DrawBehaviour(UiContext c)
    {
        var o = c.State.Input.Options;
        var rowH = c.M.RowH * 0.7f;
        if (Widgets.BeginPanel(c, "##behaviour"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(c.M.ItemSpacing.X, c.M.Gap * 0.6f));
            Widgets.SectionLabel(c, "ПОВЕДЕНИЕ");
            var v = o.GiveFocus;
            if (Widgets.ToggleRow(c, "##focus", "Отдавать фокус окну при клике", ref v, null, true, 0, rowH))
                Set(c, o with { GiveFocus = v });
            v = o.ReturnCursor;
            if (Widgets.ToggleRow(c, "##cursor", "Возвращать курсор мыши", ref v, null, true, 0, rowH))
                Set(c, o with { ReturnCursor = v });
            v = o.LongPressRightClick;
            if (Widgets.ToggleRow(c, "##rclick", "Долгое нажатие курка = правый клик", ref v, null, true, 0, rowH))
                Set(c, o with { LongPressRightClick = v });
            v = o.KeepUpright;
            if (Widgets.ToggleRow(c, "##upright", "Держать окна вертикально при перетаскивании", ref v, null, true, 0, rowH))
                Set(c, o with { KeepUpright = v });
            v = o.Haptics;
            if (Widgets.ToggleRow(c, "##haptics", "Вибрация", ref v, null, true, 0, rowH))
                Set(c, o with { Haptics = v });
            v = o.ControllersOnly;
            if (Widgets.ToggleRow(c, "##controllersOnly", "Только контроллеры", ref v, null, true, 0, rowH))
                Set(c, o with { ControllersOnly = v });
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Включено: лазеры и кнопки работают только с контроллеров, отслеживание рук игнорируется");
            ImGui.PopFont();
            v = o.GazeOnly;
            if (Widgets.ToggleRow(c, "##gaze", "Только в направлении взгляда", ref v, null, true, 0, rowH))
                Set(c, o with { GazeOnly = v });
            if (o.GazeOnly)
            {
                var cone = o.GazeConeDeg;
                if (Widgets.StepSliderRow(c, "##gazecone", "Угол обзора", ref cone, 20f, 120f, 5f, "%.0f град."))
                    Set(c, o with { GazeConeDeg = cone });
            }
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Включено: кликать и переносить можно только то, что перед очками. Начатое действие продолжается до отпускания кнопок, даже если отвернуться");
            ImGui.PopFont();
            ImGui.PopStyleVar();
        }
        Widgets.EndPanel();
    }

    static void DrawStatus(UiContext c)
    {
        var s = c.State;
        var i = s.Input;
        var keyW = c.IsDashboard ? 190f : 150f;
        if (Widgets.BeginPanel(c, "##instatus"))
        {
            Widgets.Section(c, "СОСТОЯНИЕ");
            Widgets.Muted(c, "Режим");
            ImGui.SameLine(keyW);
            Widgets.Dot(c, i.InteractMode ? c.T.Good : c.T.TextMuted);
            Widgets.Colored(i.InteractMode ? c.T.Good : c.T.TextMuted, i.InteractMode ? "Взаимодействие" : "Пассивный");

            var hovered = Title(s, i.HoveredOverlayId);
            var grabbed = Title(s, i.GrabbedOverlayId);
            var maxW = ImGui.GetContentRegionAvail().X - keyW;
            Widgets.KeyValue(c, "Под лазером", Widgets.Ellipsis(hovered ?? "ничего", maxW), hovered == null ? c.T.TextMuted : null, keyW);
            Widgets.KeyValue(c, "Схвачено", Widgets.Ellipsis(grabbed ?? "ничего", maxW), grabbed == null ? c.T.TextMuted : null, keyW);
            Widgets.KeyValue(c, "Ввод игре", i.BlockingGame ? "заблокирован" : "проходит", i.BlockingGame ? c.T.Warn : c.T.Good, keyW);
            var ctl = s.Controllers;
            Widgets.KeyValue(c, "Контроллеры", (ctl.Left ? "левый" : "левого нет") + ", " + (ctl.Right ? "правый" : "правого нет"),
                ctl.Left && ctl.Right ? null : c.T.Warn, keyW);
        }
        Widgets.EndPanel();
    }

    static string? Title(AppState s, string? id) => id == null ? null : s.Overlays.FirstOrDefault(o => o.Id == id)?.Title ?? id;

    static void DrawHelp(UiContext c)
    {
        if (Widgets.BeginPanel(c, "##help"))
        {
            Widgets.Section(c, "УПРАВЛЕНИЕ");
            Widgets.Small(c, "Переназначается в SteamVR Input");
            Widgets.Space(c, 0.25f);
            // key column fits widest key
            ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
            var keyW = Help.Max(h => ImGui.CalcTextSize(h.Key).X) + c.M.Gap;
            ImGui.PopFont();
            var x0 = ImGui.GetCursorPosX();
            var valW = ImGui.GetContentRegionAvail().X - keyW;
            foreach (var (key, what) in Help)
            {
                Widgets.Bold(c, key);
                ImGui.SameLine(x0 + keyW);
                Widgets.Muted(c, Widgets.Ellipsis(what, valW));
            }
        }
        Widgets.EndPanel();
    }
}
