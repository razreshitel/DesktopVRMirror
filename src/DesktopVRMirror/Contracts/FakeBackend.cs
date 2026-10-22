namespace DesktopVRMirror.Contracts;

// stub data for UI work
public sealed class FakeBackend : IBackend
{
    readonly object _lock = new();
    readonly List<MonitorInfo> _monitors = new()
    {
        new("\\\\.\\DISPLAY1", "DISPLAY1", 0, 0, 2560, 1440, true),
        new("\\\\.\\DISPLAY2", "DISPLAY2", 2560, 0, 1920, 1080, false),
        new("\\\\.\\DISPLAY3", "DISPLAY3", -1080, -240, 1080, 1920, false),
    };
    readonly Dictionary<string, OverlayView> _overlays = new();
    AppState _state = AppState.Empty;

    public ActionRegistry Actions { get; } = new();

    public FakeBackend()
    {
        Actions.Register(new ActionInfo(ActionIds.ToggleAllLocked, "Lock all windows", "lock", () => Toggle(true), () => _state.AllLocked));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllClickThrough, "Click through all", "pointer-off", () => Toggle(false), () => _state.AllClickThrough));
        Actions.Register(new ActionInfo(ActionIds.Recenter, "Recenter", "target", () => { }));
        SetMonitorEnabled(_monitors[0].Id, true);
    }

    public AppState State
    {
        get { lock (_lock) return _state; }
    }

    public void SetMonitorEnabled(string monitorId, bool enabled)
    {
        lock (_lock)
        {
            var id = "mon:" + monitorId;
            if (!enabled) _overlays.Remove(id);
            else if (!_overlays.ContainsKey(id))
            {
                var m = _monitors.First(x => x.Id == monitorId);
                _overlays[id] = new OverlayView(id, m.Name, SourceKind.Monitor, m.Id, AnchorKind.World, true, true,
                    2f, 1f, 0f, CropRect.Full, false, false, m.Width, m.Height, 60f, true);
            }
            Rebuild();
        }
    }

    public void UpdateOverlay(OverlayPatch p)
    {
        lock (_lock)
        {
            if (!_overlays.TryGetValue(p.Id, out var o)) return;
            _overlays[p.Id] = o with
            {
                Enabled = p.Enabled ?? o.Enabled,
                WidthMeters = p.WidthMeters ?? o.WidthMeters,
                Alpha = p.Alpha ?? o.Alpha,
                Curvature = p.Curvature ?? o.Curvature,
                Crop = p.Crop ?? o.Crop,
                Cursor = p.Cursor ?? o.Cursor,
                Locked = p.Locked ?? o.Locked,
                ClickThrough = p.ClickThrough ?? o.ClickThrough,
            };
            Rebuild();
        }
    }

    public void SetTheme(string themeId)
    {
        lock (_lock) _state = _state with { ThemeId = themeId };
    }

    void Toggle(bool locked)
    {
        lock (_lock)
            _state = locked ? _state with { AllLocked = !_state.AllLocked } : _state with { AllClickThrough = !_state.AllClickThrough };
    }

    void Rebuild() => _state = _state with
    {
        Monitors = _monitors,
        Overlays = _overlays.Values.ToList(),
        Vr = new VrStatus(VrConnection.Connected, null, true, 72f),
    };
}
