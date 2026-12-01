using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// floor level, wall drawing, boundary look
public sealed class RoomPage
{
    static readonly string[] ShowNames = { "Всегда", "Рядом", "Выключены" };
    static readonly string[] KindNames = { "Линия", "Стена" };
    static readonly uint[] Palette = { 0xFFFFFF, 0x9CC8FF, 0x7EE0B5, 0xFFE27A, 0xFFB066, 0xFF7A7A, 0xD39BFF };

    public void Draw(UiContext c)
    {
        var r = c.State.Room;
        var st = c.State.RoomStatus;
        Widgets.Heading(c, "Разметка комнаты");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.5f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##rleft", leftW, avail.Y);
        DrawFloor(c, st);
        Widgets.Space(c);
        DrawWalls(c, st);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##rright", rightW, avail.Y);
        DrawShow(c, r);
        Widgets.Space(c);
        DrawLook(c, r);
        Widgets.EndColumn();
    }

    static void Set(UiContext c, RoomSettings r) => c.Backend.SetRoom(r);

    static void Hint(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, text);
        ImGui.PopFont();
    }

    static string Cm(float m) => MathF.Abs(m) < 0.005f ? "как у SteamVR" : $"{m * 100:+0;-0} см от пола SteamVR";

    static void DrawFloor(UiContext c, RoomStatus st)
    {
        if (Widgets.BeginPanel(c, "##rfloor"))
        {
            Widgets.SectionLabel(c, "УРОВЕНЬ ПОЛА");
            var vr = c.State.Vr.Connection == VrConnection.Connected;
            var measuring = st.Tool == RoomTool.Floor;
            Widgets.KeyValue(c, "Пол", st.Floor is { } f ? Cm(f) : "пол SteamVR");
            if (measuring) Widgets.KeyValue(c, "Замер", st.Measured is { } m ? Cm(m) : "нет контроллеров", c.T.Accent);
            Widgets.Space(c, 0.5f);
            var w = ImGui.GetContentRegionAvail().X;
            if (measuring)
            {
                var bw = (w - c.M.Gap) / 2;
                if (Widgets.BigButton(c, "Задать уровень пола", bw, accent: true, enabled: st.Measured != null)) c.Backend.RoomFloor();
                ImGui.SameLine(0, c.M.Gap);
                if (Widgets.BigButton(c, "Отмена", bw)) c.Backend.RoomFloor(true);
            }
            else if (Widgets.BigButton(c, "Задать уровень пола", w, enabled: vr)) c.Backend.RoomFloor();
            Widgets.Space(c, 0.5f);
            Hint(c, measuring
                ? "Положи контроллер на пол, подними и нажми кнопку ещё раз. Берётся самая низкая точка за время замера, круг из точек показывает её."
                : "Нажми, положи один контроллер на пол, подними его и нажми ещё раз. Пока идёт замер, вокруг тебя виден круг из точек.");
        }
        Widgets.EndPanel();
    }

    static void DrawWalls(UiContext c, RoomStatus st)
    {
        if (Widgets.BeginPanel(c, "##rwalls"))
        {
            Widgets.SectionLabel(c, "СТЕНЫ");
            var vr = c.State.Vr.Connection == VrConnection.Connected;
            var drawing = st.Tool == RoomTool.Draw;
            Widgets.KeyValue(c, "Обводок", st.Strokes.ToString());
            Widgets.KeyValue(c, "Площадь", st.AreaM2 > 0 ? $"{st.AreaM2:0.0} м²" : "нет");
            Widgets.Space(c, 0.5f);
            var w = ImGui.GetContentRegionAvail().X;
            if (Widgets.BigButton(c, drawing ? "Готово" : "Нарисовать стены", w, accent: drawing, enabled: vr || drawing)) c.Backend.RoomDraw();
            var bw = (w - c.M.Gap) / 2;
            if (Widgets.BigButton(c, "Отменить обводку", bw, enabled: st.CanUndo)) c.Backend.RoomUndo();
            ImGui.SameLine(0, c.M.Gap);
            if (Widgets.BigButton(c, "Очистить", bw, danger: true, enabled: st.Strokes > 0)) c.Backend.RoomClear();
            Widgets.Space(c, 0.5f);
            Hint(c, drawing
                ? "Закрой меню SteamVR, наведи луч на пол и обводи комнату, удерживая триггер. Незамкнутая обводка замыкается прямой. Каждая новая обводка добавляет свою площадь к уже нарисованной. Луч, наведённый на окно, кликает по окну как обычно. Пока идёт рисование, игра не получает нажатия контроллеров."
                : "Обведи комнату лучом контроллера по полу. Дорисовка расширяет область: полукруг поверх стороны квадрата добавит этот полукруг. «Отменить» после «Очистить» вернёт всё.");
        }
        Widgets.EndPanel();
    }

    static void DrawShow(UiContext c, RoomSettings r)
    {
        if (Widgets.BeginPanel(c, "##rshow"))
        {
            Widgets.SectionLabel(c, "ПОКАЗ");
            var pick = Widgets.Segmented(c, "show", ShowNames, (int)r.Visibility);
            if (pick >= 0) Set(c, r with { Visibility = (RoomVisibility)pick });
            if (r.Visibility == RoomVisibility.Near)
            {
                Widgets.Space(c, 0.5f);
                var d = r.NearDistance;
                if (Widgets.StepSliderRow(c, "near", "Расстояние", ref d, 0.2f, 3f, 0.05f, "%.2f м")) Set(c, r with { NearDistance = d });
            }
            Widgets.Space(c, 0.5f);
            Hint(c, r.Visibility switch
            {
                RoomVisibility.Always => "Граница видна постоянно.",
                RoomVisibility.Near => "Участок стены проявляется, когда голова или контроллер ближе этого расстояния.",
                _ => "Граница скрыта. Во время замера пола и рисования она всё равно видна.",
            });
        }
        Widgets.EndPanel();
    }

    static void DrawLook(UiContext c, RoomSettings r)
    {
        if (Widgets.BeginPanel(c, "##rlook"))
        {
            Widgets.SectionLabel(c, "ВИД");
            var pick = Widgets.Segmented(c, "kind", KindNames, r.Walls ? 1 : 0);
            if (pick >= 0) Set(c, r with { Walls = pick == 1 });
            Widgets.Space(c, 0.5f);
            if (r.Walls)
            {
                var h = r.Height;
                if (Widgets.StepSliderRow(c, "height", "Высота", ref h, 0.1f, 3f, 0.05f, "%.2f м")) Set(c, r with { Height = h });
            }
            var t = MathF.Round((1 - r.Opacity) * 100f);
            if (Widgets.StepSliderRow(c, "transp", "Прозрачность", ref t, 0, 95, 5, "%.0f%%")) Set(c, r with { Opacity = 1 - t / 100f });
            Widgets.Space(c, 0.5f);
            Swatches(c, r);
            Widgets.Space(c, 0.5f);
            Hint(c, r.Walls
                ? "Стена из сетки, рядов в ней тем больше, чем выше стена."
                : "Тонкая линия по контуру на уровне пола.");
        }
        Widgets.EndPanel();
    }

    static Vector4 Rgb(uint c) => new(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f, 1f);

    static void Swatches(UiContext c, RoomSettings r)
    {
        ImGui.TextUnformatted("Цвет");
        var fp = ImGui.GetStyle().FramePadding;
        var gap = c.M.Gap * 0.5f;
        var n = Palette.Length + 1;
        var size = MathF.Min((c.M.FontSize + fp.Y * 2) * 1.2f, (ImGui.GetContentRegionAvail().X - gap * (n - 1) - 6) / n);
        var dl = ImGui.GetWindowDrawList();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 3);
        for (int i = 0; i < Palette.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            var p = ImGui.GetCursorScreenPos();
            ImGui.PushID(i);
            if (ImGui.InvisibleButton("##sw", new Vector2(size, size))) Set(c, r with { Color = Palette[i] });
            ImGui.PopID();
            dl.AddRectFilled(p, p + new Vector2(size), Widgets.U32(Rgb(Palette[i])), 4f);
            if (Palette[i] == r.Color) dl.AddRect(p - new Vector2(3), p + new Vector2(size + 3), Widgets.U32(c.T.Accent), 6f, ImDrawFlags.None, 2.5f);
        }
        // own color, picker popup
        ImGui.SameLine(0, gap);
        var col = new Vector3(Rgb(r.Color).X, Rgb(r.Color).Y, Rgb(r.Color).Z);
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.PickerHueBar;
        var custom = !Palette.Contains(r.Color);
        var cp = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2((size - ImGui.GetFontSize()) / 2, (size - ImGui.GetFontSize()) / 2));
        if (ImGui.ColorEdit3("##custom", ref col, flags))
        {
            uint u = ((uint)MathF.Round(col.X * 255) << 16) | ((uint)MathF.Round(col.Y * 255) << 8) | (uint)MathF.Round(col.Z * 255);
            Set(c, r with { Color = u });
        }
        ImGui.PopStyleVar();
        if (custom) dl.AddRect(cp - new Vector2(3), cp + new Vector2(size + 3), Widgets.U32(c.T.Accent), 6f, ImDrawFlags.None, 2.5f);
        else
        {
            // plus mark: pick your own
            var m = cp + new Vector2(size / 2);
            var a = size * 0.22f;
            var th = MathF.Max(2f, size * 0.07f);
            var ink = Widgets.U32(new Vector4(0.1f, 0.1f, 0.12f, 1f));
            dl.AddRectFilled(m - new Vector2(a, th / 2), m + new Vector2(a, th / 2), ink);
            dl.AddRectFilled(m - new Vector2(th / 2, a), m + new Vector2(th / 2, a), ink);
        }
    }
}
