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

    public void Draw(UiContext c)
    {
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
        Widgets.EndColumn();
    }

    static void Set(UiContext c, InputOptions o) => c.Backend.SetInputOptions(o);

    static void DrawLaser(UiContext c)
    {
        var o = c.State.Input.Options;
        if (Widgets.BeginPanel(c, "##laser"))
        {
            Widgets.Section(c, "ЛАЗЕР");
            Widgets.Small(c, "Когда показывать лазеры");
            var m = Widgets.Segmented(c, "mode", LaserModes, (int)o.LaserMode);
            if (m >= 0) Set(c, o with { LaserMode = (LaserMode)m });

            Widgets.Space(c, 0.5f);
            Widgets.Small(c, "Источник позы луча");
            var p = Widgets.Segmented(c, "pose", PoseNames, (int)o.PointerPose);
            if (p >= 0) Set(c, o with { PointerPose = (PointerPose)p });
            Widgets.Small(c, "Подберите источник и наклон, чтобы луч совпал с лазером VRChat");

            Widgets.Space(c, 0.5f);
            var pitch = o.PointerPitchDeg;
            if (Widgets.SliderRow(c, "##pitch", "Наклон луча", ref pitch, -45f, 45f, "%.0f град."))
                Set(c, o with { PointerPitchDeg = pitch });
        }
        Widgets.EndPanel();
    }

    static void DrawBehaviour(UiContext c)
    {
        var o = c.State.Input.Options;
        var rowH = c.M.RowH * 0.8f;
        if (Widgets.BeginPanel(c, "##behaviour"))
        {
            Widgets.Section(c, "ПОВЕДЕНИЕ");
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
            Widgets.Small(c, "Остановка лазера на окнах: на странице Оверлеи, сейчас " + (o.BlockGameWhenPointing ? "включена" : "выключена"));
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
        var keyW = c.IsDashboard ? 250f : 190f;
        if (Widgets.BeginPanel(c, "##help"))
        {
            Widgets.Section(c, "УПРАВЛЕНИЕ");
            Widgets.Small(c, "Переназначается в SteamVR Input");
            Widgets.Space(c, 0.25f);
            foreach (var (key, what) in Help)
            {
                Widgets.Bold(c, key);
                ImGui.SameLine(keyW);
                Widgets.Muted(c, what);
            }
        }
        Widgets.EndPanel();
    }
}
