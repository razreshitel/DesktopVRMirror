using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// SlimeVR server: output, resets, batteries
public sealed class SlimePage
{
    static readonly (SlimeResetKind Kind, string Title, string Hint)[] Resets =
    {
        (SlimeResetKind.Yaw, "Горизонтальный сброс", "Стоя прямо, исправляет поворот"),
        (SlimeResetKind.Full, "Полный сброс", "Стоя прямо, смотреть вперёд"),
        (SlimeResetKind.Mounting, "Сброс крепления", "Поза лыжника: ноги и руки согнуты, корпус вперёд"),
    };

    public void Draw(UiContext c)
    {
        Widgets.Heading(c, "SlimeVR");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.5f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##sleft", leftW, avail.Y);
        DrawOutput(c);
        Widgets.Space(c);
        DrawResets(c);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##sright", rightW, avail.Y);
        DrawBatteries(c);
        Widgets.EndColumn();
    }

    static void Hint(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, text);
        ImGui.PopFont();
    }

    static string Trackers(int n) => n % 10 == 1 && n % 100 != 11 ? $"{n} трекер"
        : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? $"{n} трекера" : $"{n} трекеров";

    static void DrawOutput(UiContext c)
    {
        var s = c.State.Slime;
        if (!Widgets.BeginPanel(c, "##sout"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "СЕРВЕР");
        Widgets.Dot(c, s.Connected ? c.T.Good : c.T.Bad);
        if (s.Connected) Widgets.Colored(c.T.Good, "Сервер SlimeVR подключён");
        else Widgets.Colored(c.T.Bad, "Сервер SlimeVR не найден");
        if (!s.Connected) Hint(c, "Запусти SlimeVR Server, связь по порту 21110 появится сама.");

        Widgets.Section(c, "ТРЕКЕРЫ В VRCHAT");
        var on = s.Sending;
        string sub;
        if (!s.Connected) sub = "нужен сервер SlimeVR";
        else if (!s.OutputsKnown) sub = "читаю настройки SlimeVR...";
        else if (!on) sub = s.Restorable ? "выключено, прежние настройки сохранены" : "выключено";
        else
        {
            var parts = new List<string>();
            if (s.SteamVrShared > 0) parts.Add($"SteamVR: {Trackers(s.SteamVrShared)}");
            if (s.VrcOsc) parts.Add("OSC для VRChat");
            sub = string.Join(", ", parts);
        }
        if (Widgets.ToggleRow(c, "##ssend", "Передавать трекеры", ref on, sub, s.Connected && s.OutputsKnown, 0, c.M.RowH))
            c.Backend.SetSlimeSending(on);
        Hint(c, "Выключено: SlimeVR перестаёт отдавать трекеры в SteamVR и выключает OSC для VRChat. Включение возвращает прежние настройки SlimeVR.");

        Widgets.Section(c, "ПАУЗА");
        var paused = s.Paused;
        if (Widgets.ToggleRow(c, "##spause", "Пауза трекинга", ref paused, "тело замирает и следует за головой", s.Connected, 0, c.M.RowH))
            c.Backend.SetSlimePaused(paused);
        Widgets.EndPanel();
    }

    static void DrawResets(UiContext c)
    {
        var s = c.State.Slime;
        if (!Widgets.BeginPanel(c, "##sreset"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "СБРОС");
        var w = ImGui.GetContentRegionAvail().X;
        foreach (var (kind, title, hint) in Resets)
        {
            var running = s.Reset is { } r && r.Kind == kind;
            var label = running ? $"{title}: через {MathF.Ceiling(s.Reset!.Remaining):0} с" : title;
            if (Widgets.BigButton(c, label + "###sr" + kind, w, accent: running, enabled: s.Connected))
                c.Backend.SlimeReset(kind);
            Hint(c, hint);
            Widgets.Space(c, 0.4f);
        }
        Hint(c, "Полный сброс через 5 с, остальные с задержкой из настроек SlimeVR. Те же кнопки есть для часов (страница Часы, каталог) и для контроллера (привязки SteamVR).");
        Widgets.EndPanel();
    }

    static void DrawBatteries(UiContext c)
    {
        var s = c.State.Slime;
        if (!Widgets.BeginPanel(c, "##sbat"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "БАТАРЕИ ТРЕКЕРОВ");
        if (!s.Connected)
        {
            Widgets.MutedWrapped(c, "Нет данных: сервер SlimeVR не подключён.");
            Widgets.EndPanel();
            return;
        }
        if (s.Trackers.Count == 0)
        {
            Widgets.MutedWrapped(c, "Сервер не видит ни одного трекера.");
            Widgets.EndPanel();
            return;
        }
        var warn = c.State.Monitor.BatteryWarnPct / 100f;
        var crit = c.State.Monitor.BatteryCriticalPct / 100f;
        Vector4 Col(float p) => p <= crit ? c.T.Bad : p <= warn ? c.T.Warn : c.T.Good;
        var m = c.State.Monitor;
        var toasts = m.TrackerBatteryToasts;
        if (Widgets.ToggleRow(c, "##strk", "Уведомлять о низком заряде", ref toasts, $"при {m.BatteryWarnPct}% и {m.BatteryCriticalPct}%, пороги на странице Мониторинг", m.BatteryToasts, 0, c.M.RowH))
            c.Backend.SetMonitor(m with { TrackerBatteryToasts = toasts });
        Widgets.Space(c, 0.5f);
        if (s.Lowest is { } low)
        {
            Widgets.Muted(c, "Самый разряженный:");
            ImGui.SameLine(0, c.M.Gap);
            Widgets.Colored(Col(low.Battery), $"{low.Name}, {low.Battery * 100f:0}%");
            Widgets.Space(c, 0.5f);
        }
        foreach (var t in s.Trackers)
        {
            ImGui.PushID(t.DeviceId);
            var known = t.Online && !float.IsNaN(t.Battery);
            var col = known ? Col(t.Battery) : c.T.TextMuted;
            var avail = ImGui.GetContentRegionAvail().X;
            var x = ImGui.GetCursorScreenPos();
            Widgets.Bold(c, t.Name);
            ImGui.SameLine(0, c.M.Gap);
            if (!t.Online) Widgets.Colored(c.T.TextMuted, "не в сети");
            else Widgets.Colored(col, (known ? $"{t.Battery * 100f:0}%" : "заряд неизвестен") + (t.Charging ? ", заряжается" : ""));
            var info = new List<string>();
            if (t.Detail != null) info.Add(t.Detail);
            if (!float.IsNaN(t.Voltage) && t.Voltage > 0) info.Add($"{t.Voltage:0.00} В");
            if (t.Runtime is { } rt && !t.Charging) info.Add(rt.TotalHours >= 1 ? $"осталось ~{(int)rt.TotalHours} ч {rt.Minutes} мин" : $"осталось ~{rt.Minutes} мин");
            if (info.Count > 0) Widgets.Small(c, string.Join(", ", info));
            var dl = ImGui.GetWindowDrawList();
            var y = ImGui.GetCursorScreenPos().Y + 2;
            var barH = c.M.Gap * 0.6f;
            dl.AddRectFilled(new Vector2(x.X, y), new Vector2(x.X + avail, y + barH), Widgets.U32(Theme.UiTheme.Mix(c.T.Panel, c.T.Text, 0.15f)), barH / 2f);
            if (known)
                dl.AddRectFilled(new Vector2(x.X, y), new Vector2(x.X + avail * Math.Clamp(t.Battery, 0f, 1f), y + barH), Widgets.U32(col), barH / 2f);
            ImGui.Dummy(new Vector2(avail, barH + 2));
            Widgets.Space(c, 0.4f);
            ImGui.PopID();
        }
        Widgets.EndPanel();
    }
}
