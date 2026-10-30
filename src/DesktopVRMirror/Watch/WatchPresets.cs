using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Watch;

public sealed record WatchPreset(string Id, string Name, string Description, int Cols, int Rows, bool Clickable, IReadOnlyList<WatchPage> Pages);

// compact layouts, no empty cells
public static class WatchPresets
{
    public const string DefaultId = "standard";

    static WatchWidget W(string type, int x, int y, int w = 1, int h = 1) => new(type, x, y, w, h);

    static WatchWidget Graph(string type, int x, int y, int w = 1, int h = 1) =>
        new(type, x, y, w, h) { Options = new Dictionary<string, string> { [WatchCatalog.OptView] = "graph" } };

    static WatchPage P(params WatchWidget[] widgets) => new(widgets);

    static string Btn(string actionId) => WatchCatalog.ButtonType(actionId);

    // four built-ins, user presets follow in the UI
    public static readonly IReadOnlyList<WatchPreset> All = new[]
    {
        new WatchPreset(DefaultId, "Стандарт", "Время, FPS, батареи и кнопки: добавить окно, все окна, сброс позиций, настройки.", 4, 2, true, new[]
        {
            P(W(WatchCatalog.Time, 0, 0, 2, 1), W(WatchCatalog.Fps, 2, 0), W(WatchCatalog.Batteries, 3, 0),
              W(WatchCatalog.AddWindow, 0, 1), W(Btn(ActionIds.ToggleGridView), 1, 1), W(Btn(ActionIds.ResetAll), 2, 1), W(Btn(ActionIds.OpenSettings), 3, 1)),
        }),
        new WatchPreset("clock", "Только часы", "Крупное время и дата.", 2, 2, false, new[]
        {
            P(W(WatchCatalog.Time, 0, 0, 2, 1), W(WatchCatalog.Date, 0, 1, 2, 1)),
        }),
        new WatchPreset("monitoring", "Мониторинг", "CPU, GPU, RAM, VRAM, температура GPU, FPS за минуту и репроекция.", 4, 2, false, new[]
        {
            P(W(WatchCatalog.Cpu, 0, 0), W(WatchCatalog.Gpu, 1, 0), W(WatchCatalog.Ram, 2, 0), W(WatchCatalog.Vram, 3, 0),
              W(WatchCatalog.GpuTemp, 0, 1), Graph(WatchCatalog.Fps, 1, 1, 2, 1), W(WatchCatalog.Reproj, 3, 1)),
        }),
        new WatchPreset("remote", "Пульт", "Только кнопки: добавить окно, сброс позиций, заблокировать все, клик сквозь все, клавиатура, настройки.", 3, 2, true, new[]
        {
            P(W(WatchCatalog.AddWindow, 0, 0), W(Btn(ActionIds.ResetAll), 1, 0), W(Btn(ActionIds.ToggleAllLocked), 2, 0),
              W(Btn(ActionIds.ToggleAllClickThrough), 0, 1), W(Btn(ActionIds.ToggleKeyboard), 1, 1), W(Btn(ActionIds.OpenSettings), 2, 1)),
        }),
    };

    public static WatchPreset Find(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All.First(p => p.Id == DefaultId);

    public static WatchSettings Apply(WatchSettings s, WatchPreset p) => s with
    {
        Cols = p.Cols,
        Rows = p.Rows,
        Clickable = true,
        PresetId = p.Id,
        Pages = p.Pages,
    };

    static bool _initialized;

    // first draw: empty pages -> preset
    public static void EnsureInitialized(IBackend backend)
    {
        if (_initialized) return;
        _initialized = true;
        var w = backend.State.Watch;
        if (w.Pages.Count > 0) return;
        // screenshots: DVRM_UI_WATCH_WIDGETS=type:x:y:w:h,...
        var adhoc = Environment.GetEnvironmentVariable("DVRM_UI_WATCH_WIDGETS");
        if (!string.IsNullOrEmpty(adhoc))
        {
            // type may contain ':'
            var widgets = adhoc.Split(',').Select(s => s.Split(':')).Where(p => p.Length >= 5)
                .Select(p => new WatchWidget(string.Join(':', p[..^4]), int.Parse(p[^4]), int.Parse(p[^3]), int.Parse(p[^2]), int.Parse(p[^1]))).ToList();
            backend.SetWatch(w with { Pages = new[] { new WatchPage(widgets) }, Cols = widgets.Max(x => x.X + x.W), Rows = widgets.Max(x => x.Y + x.H) });
            return;
        }
        // screenshots: DVRM_UI_WATCH_PRESET
        backend.SetWatch(Apply(w, Find(Environment.GetEnvironmentVariable("DVRM_UI_WATCH_PRESET") ?? w.PresetId)));
    }
}
