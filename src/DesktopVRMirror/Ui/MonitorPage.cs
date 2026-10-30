using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Watch;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// pc and vr stats, batteries, toast settings
public sealed class MonitorPage
{
    readonly WatchRenderer _renderer = new();

    static WatchWidget G(string type, int x, int y, int w = 2, int h = 1) =>
        new(type, x, y, w, h) { Options = new Dictionary<string, string> { [WatchCatalog.OptView] = "graph" } };

    static readonly WatchWidget[] Tiles =
    {
        G(WatchCatalog.Cpu, 0, 0), G(WatchCatalog.Gpu, 2, 0),
        G(WatchCatalog.Ram, 0, 1), G(WatchCatalog.Vram, 2, 1),
        G(WatchCatalog.GpuTemp, 0, 2), G(WatchCatalog.Fps, 2, 2),
        G(WatchCatalog.Reproj, 0, 3), new WatchWidget(WatchCatalog.GpuPower, 2, 3, 1, 1), new WatchWidget(WatchCatalog.FrameTime, 3, 3, 1, 1),
    };

    public void Draw(UiContext c)
    {
        Widgets.Heading(c, "Мониторинг");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.55f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##mleft", leftW, avail.Y);
        DrawStats(c);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##mright", rightW, avail.Y);
        DrawBatteries(c);
        Widgets.Space(c);
        DrawToasts(c);
        Widgets.EndColumn();
    }

    static void Hint(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, text);
        ImGui.PopFont();
    }

    void DrawStats(UiContext c)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##mstats"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ПК И VR, ПОСЛЕДНЯЯ МИНУТА");
        Widgets.Small(c, string.IsNullOrEmpty(s.Pc.GpuName) ? "Видеокарта не определена" : s.Pc.GpuName);
        Widgets.Space(c, 0.25f);
        var cell = MathF.Floor(ImGui.GetContentRegionAvail().X / 4f);
        var origin = ImGui.GetCursorScreenPos();
        var frame = new WatchRenderer.Frame
        {
            Backend = c.Backend,
            State = s,
            T = c.T,
            Fonts = c.Fonts,
            Origin = origin,
            Cell = cell,
            Interactive = false,
            ShowAll = true,
            Time = c.Frame.Time,
        };
        _renderer.Draw(frame, Tiles);
        Widgets.EndOverlap(origin + new Vector2(0, cell * 4 + c.M.Gap * 0.5f));
        Hint(c, "Те же виджеты можно поставить на часы: страница Часы, каталог, вид Число / Полоса / График.");
        Widgets.EndPanel();
    }

    static string SourceName(BatterySource src) => src switch
    {
        BatterySource.PicoLog => "лог Pico",
        BatterySource.Adb => "adb",
        _ => "OpenVR",
    };

    static (string Text, Vector4 Color) AdbText(UiContext c, AdbState a) => a switch
    {
        AdbState.Ok => ("adb: работает", c.T.Good),
        AdbState.NotFound => ("adb не найден", c.T.Bad),
        AdbState.NoDevice => ("adb: шлем не подключён по adb", c.T.Warn),
        AdbState.Unauthorized => ("adb: разреши отладку в шлеме", c.T.Warn),
        _ => ("adb: выключено", c.T.TextMuted),
    };

    readonly byte[] _adbBuf = new byte[512];
    bool _adbLoaded;

    string AdbBufText()
    {
        var n = Array.IndexOf(_adbBuf, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_adbBuf, 0, n < 0 ? _adbBuf.Length : n).Trim();
    }

    // adb battery source
    unsafe void DrawAdb(UiContext c)
    {
        var m = c.State.Monitor;
        if (!_adbLoaded)
        {
            _adbLoaded = true;
            var bytes = System.Text.Encoding.UTF8.GetBytes(m.AdbPath ?? "");
            Array.Copy(bytes, _adbBuf, Math.Min(bytes.Length, _adbBuf.Length - 1));
        }
        Widgets.Space(c, 0.25f);
        var adb = m.AdbBattery;
        if (Widgets.ToggleRow(c, "##adb", "Заряд шлема через adb", ref adb, "Если лог Pico Connect молчит", true, 0, c.M.RowH))
            c.Backend.SetMonitor(m with { AdbBattery = adb });
        var (text, color) = AdbText(c, c.State.Adb);
        Widgets.Dot(c, color);
        Widgets.Colored(color, text);
        var labelW = c.IsDashboard ? 130f : 100f;
        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
        ImGui.TextUnformatted("Путь к adb");
        ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + labelW, y));
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        bool changed;
        fixed (byte* p = _adbBuf)
            changed = ImGui.InputTextWithHint("##adbpath", "авто: PATH или Android SDK", p, (nuint)_adbBuf.Length, ImGuiInputTextFlags.None);
        if (changed)
        {
            var path = AdbBufText();
            c.Backend.SetMonitor(m with { AdbPath = path.Length == 0 ? null : path });
        }
        Hint(c, "Пусто: ищется в PATH и Android SDK. Нужна отладка по USB или Wi-Fi в шлеме.");
    }

    static string Age(DateTime at)
    {
        var sec = (DateTime.Now - at).TotalSeconds;
        if (sec < 5) return "только что";
        if (sec < 90) return $"{sec:0} с назад";
        return $"{sec / 60:0} мин назад";
    }

    void DrawBatteries(UiContext c)
    {
        var s = c.State;
        if (!Widgets.BeginPanel(c, "##mbat"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "БАТАРЕИ");
        if (s.Batteries.Count == 0) Widgets.MutedWrapped(c, "Нет данных: SteamVR не отдаёт заряд, лог Pico Connect не найден.");
        var warn = s.Monitor.BatteryWarnPct / 100f;
        var crit = s.Monitor.BatteryCriticalPct / 100f;
        foreach (var b in s.Batteries)
        {
            ImGui.PushID(b.Name + (int)b.Device);
            var col = b.Percent <= crit ? c.T.Bad : b.Percent <= warn ? c.T.Warn : c.T.Good;
            var avail = ImGui.GetContentRegionAvail().X;
            var x = ImGui.GetCursorScreenPos();
            Widgets.Bold(c, b.Name);
            ImGui.SameLine(0, c.M.Gap);
            Widgets.Colored(col, $"{b.Percent * 100f:0}%" + (b.Charging ? ", заряжается" : ""));
            Widgets.Small(c, $"{SourceName(b.Source)}, {Age(b.UpdatedAt)}");
            var dl = ImGui.GetWindowDrawList();
            var y = ImGui.GetCursorScreenPos().Y + 2;
            var barH = c.M.Gap * 0.6f;
            dl.AddRectFilled(new Vector2(x.X, y), new Vector2(x.X + avail, y + barH), Widgets.U32(Theme.UiTheme.Mix(c.T.Panel, c.T.Text, 0.15f)), barH / 2f);
            dl.AddRectFilled(new Vector2(x.X, y), new Vector2(x.X + avail * Math.Clamp(b.Percent, 0f, 1f), y + barH), Widgets.U32(col), barH / 2f);
            ImGui.Dummy(new Vector2(avail, barH + 2));
            Widgets.Space(c, 0.4f);
            ImGui.PopID();
        }
        DrawAdb(c);
        Widgets.EndPanel();
    }

    static void DrawToasts(UiContext c)
    {
        var m = c.State.Monitor;
        if (!Widgets.BeginPanel(c, "##mtoast"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "УВЕДОМЛЕНИЯ");
        var rowH = c.M.RowH * 0.85f;
        var labelW = c.IsDashboard ? 150f : 115f;

        var bat = m.BatteryToasts;
        if (Widgets.ToggleRow(c, "##battoast", "Уведомление при низком заряде", ref bat, null, true, 0, rowH))
            c.Backend.SetMonitor(m with { BatteryToasts = bat });
        // per device kind, under the master
        var indent = c.M.Gap * 2;
        var subW = ImGui.GetContentRegionAvail().X - indent;
        var subH = c.M.RowH * 0.7f;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
        var hmd = m.HmdBatteryToasts;
        if (Widgets.ToggleRow(c, "##hmdtoast", "Шлем", ref hmd, null, bat, subW, subH))
            c.Backend.SetMonitor(m with { HmdBatteryToasts = hmd });
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
        var ctl = m.ControllerBatteryToasts;
        if (Widgets.ToggleRow(c, "##ctltoast", "Контроллеры", ref ctl, null, bat, subW, subH))
            c.Backend.SetMonitor(m with { ControllerBatteryToasts = ctl });
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
        var trk = m.TrackerBatteryToasts;
        if (Widgets.ToggleRow(c, "##trktoast", "Трекеры SlimeVR", ref trk, null, bat, subW, subH))
            c.Backend.SetMonitor(m with { TrackerBatteryToasts = trk });
        var warn = (float)m.BatteryWarnPct;
        if (Widgets.StepSliderRow(c, "##warn", "Предупредить", ref warn, 5f, 60f, 1f, "%.0f %%", labelW))
            c.Backend.SetMonitor(m with { BatteryWarnPct = (int)warn, BatteryCriticalPct = Math.Min(m.BatteryCriticalPct, (int)warn - 1) });
        var crit = (float)m.BatteryCriticalPct;
        if (Widgets.StepSliderRow(c, "##crit", "Критично", ref crit, 1f, MathF.Max(1f, warn - 1f), 1f, "%.0f %%", labelW))
            c.Backend.SetMonitor(m with { BatteryCriticalPct = (int)crit });
        Hint(c, "Шлем, контроллеры и трекеры: уведомление на каждом пороге, вибрация по настройке ввода.");

        Widgets.Space(c, 0.5f);
        var fps = m.FpsDropToast;
        if (Widgets.ToggleRow(c, "##fpstoast", "Уведомление при просадке FPS", ref fps, null, true, 0, rowH))
            c.Backend.SetMonitor(m with { FpsDropToast = fps });
        Hint(c, "Когда FPS игры ниже 90 процентов частоты шлема дольше 5 секунд.");

        Widgets.Space(c, 0.5f);
        if (Widgets.BigButton(c, "Показать пробное уведомление", c.IsDashboard ? 330 : 260))
            c.Backend.ShowToast(new Toast(0, "Проверка уведомлений", "Так выглядит уведомление перед глазами", ToastLevel.Info, DateTime.Now.AddSeconds(8)) { Icon = "info", Source = "test" });
        Widgets.Small(c, c.State.Toasts.Count == 0 ? "Уведомлений сейчас нет" : $"Уведомлений сейчас: {c.State.Toasts.Count}");

        Widgets.Section(c, "УВЕДОМЛЕНИЯ ОТ ПРОГРАММ");
        var n = c.State.Notify;
        var busy = n.Error != null && n.Error.Contains("занят", StringComparison.OrdinalIgnoreCase);
        Widgets.Dot(c, n.Listening ? c.T.Good : n.Error != null ? c.T.Bad : c.T.TextMuted);
        if (n.Listening) Widgets.Colored(c.T.Good, $"Приём на UDP-порту {n.Port}");
        else if (n.Error != null) Widgets.Colored(c.T.Bad, busy ? $"Порт {n.Port} занят другой программой (запущен XSOverlay?)" : n.Error);
        else Widgets.Muted(c, "Приём выключен");
        Widgets.EndPanel();
    }
}
