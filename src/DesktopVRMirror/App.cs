using System.Collections.Concurrent;
using System.Diagnostics;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using DesktopVRMirror.Tray;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

sealed class App : IBackend, IDisposable
{
    readonly OpenVrRuntime _vr = new();
    readonly SettingsStore _settings = new();
    readonly ConcurrentQueue<Action> _queue = new();
    readonly ManualResetEventSlim _stop = new();
    readonly Dictionary<string, (int frames, long ticks, float fps)> _fps = new();
    D3DDevice? _dev;
    OverlayManager? _overlays;
    DashboardPanel? _dashboard;
    Thread? _thread;
    long _nextConnect;
    List<MonitorSource.Monitor> _monitors = new();
    long _monitorsAt;

    SettingsWindow? _window;
    ImGuiSurface? _windowSurface;
    SwapChainTarget? _windowTarget;

    public ActionRegistry Actions { get; } = new();
    volatile AppState _state = AppState.Empty;
    public AppState State => _state;
    public event Action? Exited;
    public event Action? SettingsRequested;

    public void Start()
    {
        _settings.Load();
        Actions.Register(new ActionInfo(ActionIds.Quit, "Выход", "power", Stop));
        Actions.Register(new ActionInfo(ActionIds.OpenSettings, "Настройки", "settings", () => SettingsRequested?.Invoke()));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllLocked, "Заблокировать все окна", "lock",
            () => Post(() => { _settings.Value.AllLocked = !_settings.Value.AllLocked; _settings.MarkDirty(); }),
            () => _settings.Value.AllLocked));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllClickThrough, "Клик сквозь все окна", "pointer-off",
            () => Post(() => { _settings.Value.AllClickThrough = !_settings.Value.AllClickThrough; _settings.MarkDirty(); }),
            () => _settings.Value.AllClickThrough));
        _vr.QuitRequested += Stop;
        _thread = new Thread(Loop) { Name = "VR", IsBackground = true };
        _thread.Start();
    }

    // run on VR thread
    public void Post(Action a) => _queue.Enqueue(a);

    public void Stop() => _stop.Set();

    public void AttachWindow(SettingsWindow w) => Post(() => _window = w);

    void Loop()
    {
        try
        {
            _dev = new D3DDevice(-1);
            Log.Info($"D3D11 on {_dev.AdapterName}");
            while (!_stop.IsSet)
            {
                while (_queue.TryDequeue(out var a))
                {
                    try { a(); }
                    catch (Exception ex) { Log.Error("Queued action", ex); }
                }

                RefreshMonitors();
                if (!_vr.Running && Environment.TickCount64 >= _nextConnect)
                {
                    _nextConnect = Environment.TickCount64 + 5000;
                    Connect();
                }

                if (_vr.Running)
                {
                    _vr.PollEvents();
                    if (_stop.IsSet) break;
                    _overlays!.Sync(_settings.Value, _monitors);
                    _overlays.Update();
                    _dashboard?.Update(this);
                }

                RenderWindow();
                _settings.Tick();
                Publish();

                if (_vr.Running)
                {
                    var sw = Stopwatch.StartNew();
                    _vr.WaitFrame(50);
                    if (sw.ElapsedMilliseconds < 2) _stop.Wait(5);
                }
                else _stop.Wait(16);
            }
        }
        catch (Exception ex)
        {
            Log.Error("VR loop crashed", ex);
        }
        finally
        {
            _settings.Tick(true);
            Teardown();
            Exited?.Invoke();
        }
    }

    void Connect()
    {
        if (!_vr.TryInit())
        {
            Log.Warn($"OpenVR init: {_vr.LastError}");
            return;
        }
        var adapter = _vr.AdapterIndex;
        if (adapter >= 0) Log.Info($"VR adapter index {adapter}");
        EnsureDefaults();
        _overlays = new OverlayManager(_dev!);
        try
        {
            _dashboard = new DashboardPanel(_dev!, new Ui.SettingsUi());
        }
        catch (Exception ex)
        {
            Log.Error("Dashboard panel", ex);
        }
    }

    void RefreshMonitors()
    {
        var now = Environment.TickCount64;
        if (now - _monitorsAt < 2000 && _monitors.Count > 0) return;
        _monitorsAt = now;
        _monitors = MonitorSource.Enumerate();
    }

    // first run: primary on
    void EnsureDefaults()
    {
        var s = _settings.Value;
        if (s.Monitors.Count > 0) return;
        var primary = _monitors.FirstOrDefault(m => m.Info.Primary) ?? _monitors.FirstOrDefault();
        if (primary == null) return;
        EnableMonitor(primary.Info.Id, true);
    }

    void EnableMonitor(string monitorId, bool enabled)
    {
        var s = _settings.Value;
        if (!s.Monitors.TryGetValue(monitorId, out var os))
        {
            os = new OverlaySettings();
            var mon = _monitors.FirstOrDefault(m => m.Info.Id == monitorId)?.Info;
            var primary = _monitors.FirstOrDefault(m => m.Info.Primary)?.Info ?? mon;
            if (mon != null && primary != null)
            {
                var (t, w) = Placement.ForMonitor(mon, primary, 2f);
                os.Transform = t;
                os.Width = w;
            }
            else os.Transform = System.Numerics.Matrix4x4.CreateTranslation(Placement.Front);
            s.Monitors[monitorId] = os;
        }
        os.Enabled = enabled;
        _settings.MarkDirty();
    }

    // IBackend

    public void SetMonitorEnabled(string monitorId, bool enabled) => Post(() => EnableMonitor(monitorId, enabled));

    public void UpdateOverlay(OverlayPatch p) => Post(() =>
    {
        if (!p.Id.StartsWith("mon:")) return;
        if (!_settings.Value.Monitors.TryGetValue(p.Id[4..], out var s)) return;
        if (p.Enabled is { } e) s.Enabled = e;
        if (p.WidthMeters is { } w) s.Width = Math.Clamp(w, Limits.WidthMin, Limits.WidthMax);
        if (p.Alpha is { } a) s.Alpha = Math.Clamp(a, Limits.AlphaMin, Limits.AlphaMax);
        if (p.Curvature is { } c) s.Curvature = Math.Clamp(c, Limits.CurvatureMin, Limits.CurvatureMax);
        if (p.Crop is { } cr) s.Crop = SanitizeCrop(cr);
        if (p.Cursor is { } cu) s.Cursor = cu;
        if (p.Locked is { } l) s.Locked = l;
        if (p.ClickThrough is { } ct) s.ClickThrough = ct;
        _overlays?.MarkDirty(p.Id);
        _settings.MarkDirty();
    });

    public void SetTheme(string themeId) => Post(() =>
    {
        _settings.Value.Theme = themeId;
        _settings.MarkDirty();
    });

    static CropRect SanitizeCrop(CropRect c)
    {
        float u0 = Math.Clamp(c.U0, 0, 0.95f), v0 = Math.Clamp(c.V0, 0, 0.95f);
        float u1 = Math.Clamp(c.U1, u0 + 0.05f, 1), v1 = Math.Clamp(c.V1, v0 + 0.05f, 1);
        return new CropRect(u0, v0, u1, v1);
    }

    void RenderWindow()
    {
        var w = _window;
        if (w == null || !w.IsShown || _dev == null) return;
        try
        {
            _windowSurface ??= CreateWindowSurface(w);
            _windowTarget ??= new SwapChainTarget(_dev, w.Hwnd, w.ClientW, w.ClientH);
            var rtv = _windowTarget.Begin(w.ClientW, w.ClientH);
            _windowSurface.Render(this, rtv, _windowTarget.Width, _windowTarget.Height);
            _windowTarget.Present();
        }
        catch (Exception ex)
        {
            Log.Error("Settings window render", ex);
            _windowTarget?.Dispose();
            _windowTarget = null;
        }
    }

    ImGuiSurface CreateWindowSurface(SettingsWindow w)
    {
        var s = new ImGuiSurface(_dev!, new Ui.SettingsUi(), UiSurfaceKind.Desktop);
        w.Input = s.Post;
        return s;
    }

    void Publish()
    {
        var now = Stopwatch.GetTimestamp();
        var s = _settings.Value;
        var views = new List<OverlayView>();
        foreach (var (monId, os) in s.Monitors)
        {
            if (!os.Enabled) continue;
            var id = OverlayManager.MonitorOverlayId(monId);
            var mon = _monitors.FirstOrDefault(m => m.Info.Id == monId)?.Info;
            var live = _overlays?.Get(id);
            float fps = 0;
            if (live != null)
            {
                var (frames, ticks, f) = _fps.GetValueOrDefault(id);
                if (ticks == 0) { ticks = now; frames = live.Frames; }
                var dt = (now - ticks) / (double)Stopwatch.Frequency;
                if (dt >= 1)
                {
                    f = (float)((live.Frames - frames) / dt);
                    frames = live.Frames;
                    ticks = now;
                }
                _fps[id] = (frames, ticks, f);
                fps = f;
            }
            views.Add(new OverlayView(id, mon?.Name ?? monId, SourceKind.Monitor, monId, os.Anchor, os.Enabled,
                live?.Texture.Texture != null, os.Width, os.Alpha, os.Curvature, os.Crop, os.Locked, os.ClickThrough,
                live?.Texture.Width ?? mon?.Width ?? 0, live?.Texture.Height ?? mon?.Height ?? 0, fps, os.Cursor));
        }
        var vr = _vr.Running
            ? new VrStatus(VrConnection.Connected, null, _vr.HmdPresent, _vr.DisplayHz)
            : new VrStatus(VrConnection.Connecting, _vr.LastError, false, 0);
        _state = new AppState(views, _monitors.Select(m => m.Info).ToList(), vr, s.AllLocked, s.AllClickThrough, s.Theme);
    }

    public void RegisterManifest(Action<string> done) => Post(() => done(_vr.Running ? Manifest.Register() : "SteamVR is not running"));
    public void UnregisterManifest(Action<string> done) => Post(() => done(_vr.Running ? Manifest.Unregister() : "SteamVR is not running"));

    void Teardown()
    {
        _windowSurface?.Dispose();
        _windowSurface = null;
        _windowTarget?.Dispose();
        _windowTarget = null;
        _dashboard?.Dispose();
        _dashboard = null;
        _overlays?.Dispose();
        _overlays = null;
        _vr.Dispose();
        _dev?.Dispose();
        _dev = null;
    }

    public void Dispose()
    {
        Stop();
        _thread?.Join(3000);
    }
}
