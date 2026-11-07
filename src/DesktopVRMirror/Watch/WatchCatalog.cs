using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Watch;

public enum WidgetGroup { Info, Button }

// catalog entry, Type is the stable id
public sealed record WidgetKind(string Type, string Title, WidgetGroup Group, int DefaultW, int DefaultH, string? ActionId = null);

public static class WatchCatalog
{
    public const string Time = "time";
    public const string Date = "date";
    public const string Fps = "fps";
    public const string FrameTime = "frametime";
    public const string Reproj = "reproj";
    public const string Batteries = "batteries";
    public const string BatteryHmd = "battery.hmd";
    public const string BatteryLeft = "battery.left";
    public const string BatteryRight = "battery.right";
    public const string Selected = "selected";
    public const string AddWindow = "addwindow";
    public const string WatchLock = "watchlock";
    public const string ButtonPrefix = "btn:";
    public const string Cpu = "cpu";
    public const string Gpu = "gpu";
    public const string Ram = "ram";
    public const string Vram = "vram";
    public const string GpuTemp = "gputemp";
    public const string GpuPower = "gpupower";
    public const string Media = "media";
    public const string SlimeBatteries = "slime.batteries";
    public const string SlimeLowest = "slime.lowest";

    // time widget options
    public const string OptFormat12 = "format12";
    public const string OptSeconds = "seconds";

    // metric view: number | bar | graph
    public const string OptView = "view";

    public static bool HasView(string type) => type is Cpu or Gpu or Ram or Vram or GpuTemp or GpuPower or Fps or Reproj;

    static readonly (string Id, string Title)[] Buttons =
    {
        (ActionIds.ToggleGridView, "Все окна"),
        (ActionIds.HideAll, "Скрыть все окна"),
        (ActionIds.Recenter, "Перецентровать"),
        (ActionIds.ResetSelected, "Сбросить окна, кроме рук"),
        (ActionIds.ResetAll, "Сбросить позиции всех"),
        (ActionIds.ArrangeAll, "Окна перед собой"),
        (ActionIds.ToggleAllLocked, "Заблокировать все"),
        (ActionIds.ToggleAllClickThrough, "Ввод только в игру"),
        (ActionIds.ToggleInteract, "Режим взаимодействия"),
        (ActionIds.ToggleKeyboard, "Клавиатура"),
        (ActionIds.NextLayout, "Раскладка окон"),
        (ActionIds.MediaStopAll, "Остановить всё"),
        (ActionIds.OpenSettings, "Настройки"),
        (ActionIds.SlimeResetYaw, "Горизонтальный сброс"),
        (ActionIds.SlimeResetFull, "Полный сброс"),
        (ActionIds.SlimeResetMounting, "Сброс крепления"),
        (ActionIds.SlimeTracking, "Трекеры в VRChat"),
        (ActionIds.SlimePause, "Пауза трекинга"),
    };

    public static readonly IReadOnlyList<WidgetKind> All = Build();

    static IReadOnlyList<WidgetKind> Build()
    {
        var list = new List<WidgetKind>
        {
            new(Time, "Время", WidgetGroup.Info, 2, 1),
            new(Date, "Дата", WidgetGroup.Info, 2, 1),
            new(Fps, "FPS", WidgetGroup.Info, 1, 1),
            new(FrameTime, "Время кадра", WidgetGroup.Info, 1, 1),
            new(Reproj, "Репроекция", WidgetGroup.Info, 1, 1),
            new(Cpu, "Процессор (CPU)", WidgetGroup.Info, 1, 1),
            new(Gpu, "Видеокарта (GPU)", WidgetGroup.Info, 1, 1),
            new(Ram, "Память (RAM)", WidgetGroup.Info, 1, 1),
            new(Vram, "Видеопамять (VRAM)", WidgetGroup.Info, 1, 1),
            new(GpuTemp, "Температура GPU", WidgetGroup.Info, 1, 1),
            new(GpuPower, "Мощность GPU", WidgetGroup.Info, 1, 1),
            new(Media, "Медиа", WidgetGroup.Info, 2, 1),
            new(Batteries, "Батареи", WidgetGroup.Info, 2, 1),
            new(BatteryHmd, "Батарея шлема", WidgetGroup.Info, 1, 1),
            new(BatteryLeft, "Батарея левого", WidgetGroup.Info, 1, 1),
            new(BatteryRight, "Батарея правого", WidgetGroup.Info, 1, 1),
            new(SlimeBatteries, "Трекеры SlimeVR", WidgetGroup.Info, 2, 2),
            new(SlimeLowest, "Самый разряженный трекер", WidgetGroup.Info, 1, 1),
            new(AddWindow, "Добавить окно", WidgetGroup.Button, 1, 1),
            new(WatchLock, "Замок часов", WidgetGroup.Button, 1, 1),
            new(Selected, "Выбранное окно", WidgetGroup.Button, 2, 2),
        };
        foreach (var (id, title) in Buttons) list.Add(new WidgetKind(ButtonType(id), title, WidgetGroup.Button, 1, 1, id));
        return list;
    }

    public static string ButtonType(string actionId) => ButtonPrefix + actionId;

    public static WidgetKind? Find(string type) => All.FirstOrDefault(k => k.Type == type);

    public static bool IsButton(string type) => Find(type)?.Group == WidgetGroup.Button;

    public static string? ActionOf(string type) => type.StartsWith(ButtonPrefix, StringComparison.Ordinal) ? type[ButtonPrefix.Length..] : null;

    // registry title wins
    public static string Title(string type, ActionRegistry? actions)
    {
        var kind = Find(type);
        var actionId = kind?.ActionId ?? ActionOf(type);
        if (actionId != null && actions?.Get(actionId) is { } a && !string.IsNullOrWhiteSpace(a.Title)) return a.Title;
        return kind?.Title ?? type;
    }
}
