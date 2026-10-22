using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// SteamVR and app status
public sealed class StatusPage
{
    public void Draw(UiContext c)
    {
        var s = c.State;
        var vr = s.Vr;
        Widgets.Heading(c, "Состояние");
        Widgets.Space(c, 0.5f);

        var keyW = c.IsDashboard ? 300f : 220f;

        if (Widgets.BeginPanel(c, "##vr"))
        {
            Widgets.Section(c, "STEAMVR");
            var (text, color) = vr.Connection switch
            {
                VrConnection.Connected => ("Подключено", c.T.Good),
                VrConnection.Connecting => ("Подключение...", c.T.Warn),
                _ => ("Не подключено", c.T.Bad),
            };
            Widgets.Muted(c, "Соединение");
            ImGui.SameLine(keyW);
            Widgets.Dot(c, color);
            Widgets.Colored(color, text);

            Widgets.KeyValue(c, "Шлем", vr.HmdPresent ? "Обнаружен" : "Не обнаружен", vr.HmdPresent ? null : c.T.TextMuted, keyW);
            Widgets.KeyValue(c, "Частота дисплея", vr.DisplayHz > 0 ? $"{vr.DisplayHz:0} Гц" : "нет данных", vr.DisplayHz > 0 ? null : c.T.TextMuted, keyW);
            if (!string.IsNullOrWhiteSpace(vr.Error))
            {
                Widgets.Muted(c, "Ошибка");
                ImGui.SameLine(keyW);
                ImGui.PushStyleColor(ImGuiCol.Text, c.T.Bad);
                ImGui.TextWrapped(vr.Error);
                ImGui.PopStyleColor();
            }
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##overlays"))
        {
            Widgets.Section(c, "ОВЕРЛЕИ");
            var mons = s.Overlays.Count(o => o.Source == SourceKind.Monitor);
            var wins = s.Overlays.Count(o => o.Source == SourceKind.Window);
            var visible = s.Overlays.Count(o => o.Visible);
            Widgets.KeyValue(c, "Мониторов", $"{s.Monitors.Count}, в VR: {mons}", null, keyW);
            Widgets.KeyValue(c, "Окон", $"{s.Windows.Count}, в VR: {wins}", null, keyW);
            Widgets.KeyValue(c, "Видимых", $"{visible}", null, keyW);
            Widgets.KeyValue(c, "Все заблокированы", s.AllLocked ? "да" : "нет", null, keyW);
            Widgets.KeyValue(c, "Клик сквозь все", s.AllClickThrough ? "да" : "нет", null, keyW);
            Widgets.KeyValue(c, "Сетка окон", s.GridView ? "показана" : "нет", null, keyW);
            var ctl = s.Controllers;
            Widgets.KeyValue(c, "Контроллеры", (ctl.Left ? "левый" : "левого нет") + ", " + (ctl.Right ? "правый" : "правого нет"),
                ctl.Left && ctl.Right ? null : c.T.Warn, keyW);
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##ui"))
        {
            Widgets.Section(c, "ИНТЕРФЕЙС");
            Widgets.KeyValue(c, "Поверхность", c.IsDashboard ? "Дашборд SteamVR" : "Окно на рабочем столе", null, keyW);
            Widgets.KeyValue(c, "Размер", $"{c.Frame.Width:0} x {c.Frame.Height:0}", null, keyW);
            Widgets.KeyValue(c, "Шрифт", c.Fonts.IsSystemFont ? "Segoe UI" : "встроенный ImGui", null, keyW);
            Widgets.KeyValue(c, "Тема", c.T.Name, null, keyW);
            Widgets.Muted(c, "Папка тем");
            ImGui.SameLine(keyW);
            Widgets.MutedWrapped(c, ThemeStore.BuiltInDir);
        }
        Widgets.EndPanel();
    }
}
