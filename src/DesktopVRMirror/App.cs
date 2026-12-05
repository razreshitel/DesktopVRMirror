using System.Collections.Concurrent;
using System.Diagnostics;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using DesktopVRMirror.Input;
using DesktopVRMirror.Tray;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

sealed partial class App : IBackend, IDisposable
{
    readonly OpenVrRuntime _vr = new();
    readonly SettingsStore _settings = new();
    readonly Devices _devices = new();
    readonly ConcurrentQueue<Action> _queue = new();
    readonly ManualResetEventSlim _stop = new();
    readonly ManualResetEventSlim _exited = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    D3DDevice? _dev;
    OverlayManager? _overlays;
    DashboardPanel? _dashboard;
    VrInput? _vrInput;
    Interaction? _interaction;
    readonly Dictionary<MirrorOverlay, DesktopTarget> _targets = new();
    WatchOverlay? _watch;
    MouseWatcher? _mouse;
    readonly AdminFocus _adminFocus = new();
    readonly Monitor.VrStatsSampler _stats = new();
    readonly Monitor.BatterySampler _batteries = new();
    Monitor.PcMonitor? _pc;
    ToastOverlay? _toastOverlay;
    Notify.XsoCompatUdpServer? _udp;
    readonly Media.SmtcController _media = new();
    readonly Slime.SlimeClient _slime = new();
    readonly List<Toast> _toasts = new();
    long _toastId;
    Thread? _thread;
    long _nextConnect;
    string? _lastInitError;
    double _lastFrame;
    long _uvProbeAt;
    readonly LoopPerf _perf = new();

    public void DevUvProbe() => Post(() =>
    {
        _uvProbeAt = Environment.TickCount64 + 4000;
        _uvProbeRestore = _settings.Value.Monitors.Where(m => !m.Value.Enabled).Select(m => m.Key).ToList();
        foreach (var k in _uvProbeRestore) _settings.Value.Monitors[k].Enabled = true;
    });

    List<string>? _uvProbeRestore;

    List<MonitorSource.Monitor> _monitors = new();
    List<WindowSource.Window> _windows = new();
    readonly Dictionary<string, WindowSource.Window> _bound = new();
    long _sourcesAt;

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
        // always clickable now
        _settings.Value.Watch = _settings.Value.Watch with { Clickable = true };
        // UI must never see the empty default state
        Publish();
        RegisterActions();
        if (_settings.Value.Input.ElevatedOnStart) StartElevatedHelper();
        StartSlime();
        _vr.QuitRequested += Stop;
        _thread = new Thread(Loop) { Name = "VR", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // run on VR thread
    public void Post(Action a) => _queue.Enqueue(a);

    public void Stop()
    {
        if (_stop.IsSet) return;
        _stop.Set();
        // VR thread may hang
        new Thread(() =>
        {
            if (_exited.Wait(5000)) return;
            Log.Warn("Exit forced, VR thread stuck");
            Environment.Exit(0);
        }) { IsBackground = true }.Start();
    }

    public void AttachWindow(SettingsWindow w) => Post(() => _window = w);

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    void Loop()
    {
        // 1 ms timer
        timeBeginPeriod(1);
        try
        {
            _dev = new D3DDevice(-1);
            Log.Info($"D3D11 on {_dev.AdapterName}");
            var quick = 0;
            while (!_stop.IsSet)
            {
                var workFrom = _clock.Elapsed.TotalMilliseconds;
                _perf.Begin(workFrom);
                _perf.Gap(workFrom);
                var now = _clock.Elapsed.TotalSeconds;
                var dt = (float)Math.Clamp(now - _lastFrame, 0, 0.1);
                _lastFrame = now;

                while (_queue.TryDequeue(out var a))
                {
                    try { a(); }
                    catch (Exception ex) { Log.Error("Queued action", ex); }
                }
                _perf.Mark("queue", _clock.Elapsed.TotalMilliseconds);

                RefreshSources(false);
                _perf.Mark("sources", _clock.Elapsed.TotalMilliseconds);
                if (!_vr.Running && Environment.TickCount64 >= _nextConnect)
                {
                    _nextConnect = Environment.TickCount64 + 5000;
                    Connect();
                }

                if (_vr.Running)
                {
                    _vr.PollEvents();
                    if (_stop.IsSet) break;
                    _devices.Update();
                    KeepWorldInRoom();
                    _perf.Mark("vr", _clock.Elapsed.TotalMilliseconds);
                    _overlays!.Sync(_settings.Value, _monitors, _bound);
                    _overlays.Quality = _settings.Value.Quality;
                    _overlays.Brightness = Input.ElevatedBridge.Pending ? 0.35f : 1f;
                    _overlays.DisplayHz = _vr.DisplayHz;
                    _overlays.Update(_devices, dt, _settings.Value.AllClickThrough, _settings.Value.AllHidden);
                    _perf.Mark("capture", _clock.Elapsed.TotalMilliseconds);
                    CheckCurrentApp();
                    _adminFocus.Tick();
                    _perf.Mark("app", _clock.Elapsed.TotalMilliseconds);
                    _media.Tick();
                    _perf.Mark("media", _clock.Elapsed.TotalMilliseconds);
                    _stats.Tick(_vr.DisplayHz);
                    _batteries.Tick();
                    _perf.Mark("battery", _clock.Elapsed.TotalMilliseconds);
                    _pc?.Tick(_stats.Current, _settings.Value.Monitor);
                    _perf.Mark("pc", _clock.Elapsed.TotalMilliseconds);
                    _toasts.RemoveAll(t => t.ExpiresAt < DateTime.Now);
                    _toastOverlay?.Update(this, _toasts.Count > 0);
                    _perf.Mark("toast", _clock.Elapsed.TotalMilliseconds);
                    UpdateInteraction(dt);
                    _perf.Mark("keyboard", _clock.Elapsed.TotalMilliseconds);
                    UpdateRoom();
                    _perf.Mark("room", _clock.Elapsed.TotalMilliseconds);
                    if (_uvProbeAt > 0 && Environment.TickCount64 > _uvProbeAt)
                    {
                        _uvProbeAt = 0;
                        SelfTest.UvProbe(_overlays.Overlays);
                        foreach (var k in _uvProbeRestore ?? new()) _settings.Value.Monitors[k].Enabled = false;
                    }
                    _dashboard?.Update(this);
                    _perf.Mark("dashboard", _clock.Elapsed.TotalMilliseconds);
                }

                RenderWindow();
                _perf.Mark("window", _clock.Elapsed.TotalMilliseconds);
                _settings.Tick();
                Publish();
                _perf.Mark("publish", _clock.Elapsed.TotalMilliseconds);

                _perf.Work(_clock.Elapsed.TotalMilliseconds - workFrom);
                if (_vr.Running)
                {
                    var waitFrom = _clock.Elapsed.TotalMilliseconds;
                    _vr.WaitFrame(50);
                    _perf.Waited(_clock.Elapsed.TotalMilliseconds - waitFrom);
                    // late frame: no sleep
                    if (_clock.Elapsed.TotalMilliseconds - waitFrom < 1)
                    {
                        _perf.Late++;
                        if (++quick >= 3) _stop.Wait(10);
                    }
                    else quick = 0;
                    _perf.Tick(_overlays, _stats.Current, _vr.DisplayHz);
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
            timeEndPeriod(1);
            _settings.Tick(true);
            Teardown();
            _exited.Set();
            Exited?.Invoke();
        }
    }

    void Connect()
    {
        if (!_vr.TryInit())
        {
            if (_vr.LastError != _lastInitError) Log.Warn($"OpenVR init: {_vr.LastError}");
            _lastInitError = _vr.LastError;
            return;
        }
        _lastInitError = null;
        var adapter = _vr.AdapterIndex;
        if (adapter >= 0) Log.Info($"VR adapter index {adapter}");
        EnsureDefaults();
        SyncManifest();
        _overlays = new OverlayManager(_dev!);
        try
        {
            _dashboard = new DashboardPanel(_dev!, new Ui.SettingsUi());
        }
        catch (Exception ex)
        {
            Log.Error("Dashboard panel", ex);
        }
        try
        {
            _vrInput = new VrInput();
            _interaction = new Interaction(_vrInput) { Options = _settings.Value.Input, InteractMode = _settings.Value.InteractMode };
            _interaction.ToggleClickThroughAll += () => SetAllClickThrough(!_settings.Value.AllClickThrough);
            _interaction.FaceRequested += id => FaceMeNow(id);
            _mouse ??= new MouseWatcher();
            _adminFocus.PhysicalTicks = () => _mouse.LastPhysicalTicks;
            _adminFocus.Bounced -= OnAdminBounced;
            _adminFocus.Bounced += OnAdminBounced;
            _interaction.PhysicalMouseTicks = () => _mouse.LastPhysicalTicks;
            StartKeyboard();
            _pc ??= new Monitor.PcMonitor();
            _pc.Toast += t => AddToast(t);
            Input.InputInjector.ElevatedBlocked -= OnElevatedBlocked;
            Input.InputInjector.ElevatedBlocked += OnElevatedBlocked;
            _udp ??= new Notify.XsoCompatUdpServer();
            _udp.Received += t => Post(() => AddToast(t));
            _toastOverlay = new ToastOverlay(_dev!, new Ui.ToastUi());
            _watch = new WatchOverlay(_dev!, new Watch.WatchUi())
            {
                Committed = s => SetWatch(s),
                Haptic = hand => _vrInput.Haptic(hand == Contracts.AnchorKind.RightHand ? Hand.Right : Hand.Left, 0.02f, 0.35f),
            };
            StartRoom();
        }
        catch (Exception ex)
        {
            Log.Error("Interaction setup", ex);
        }
    }

    Task<(List<MonitorSource.Monitor>, List<WindowSource.Window>)>? _sourcesJob;

    void RefreshSources(bool force)
    {
        if (_sourcesJob is { IsCompleted: true } || force && _sourcesJob != null)
        {
            var job = _sourcesJob!;
            _sourcesJob = null;
            try
            {
                (_monitors, _windows) = job.Result;
                BindWindows();
            }
            catch (Exception ex) { Log.Warn($"Sources: {ex.InnerException?.Message ?? ex.Message}"); }
        }
        var now = Environment.TickCount64;
        if (!force && (_sourcesJob != null || now - _sourcesAt < 2000 && _monitors.Count > 0)) return;
        _sourcesAt = now;
        if (force || _monitors.Count == 0)
        {
            _monitors = MonitorSource.Enumerate();
            _windows = WindowSource.Enumerate();
            BindWindows();
            return;
        }
        // off the VR thread
        _sourcesJob = Task.Run(() => (MonitorSource.Enumerate(), WindowSource.Enumerate()));
    }

    // settings entry to live window
    void BindWindows()
    {
        var alive = _windows.ToDictionary(w => w.Handle);
        foreach (var key in _bound.Keys.ToList())
            if (!alive.ContainsKey(_bound[key].Handle)) _bound.Remove(key);

        var used = _bound.Values.Select(w => w.Handle).ToHashSet();
        foreach (var (key, ws) in _settings.Value.Windows)
        {
            if (_bound.TryGetValue(key, out var b))
            {
                _bound[key] = alive[b.Handle];
                continue;
            }
            var match = _windows.FirstOrDefault(w => !used.Contains(w.Handle) && w.Info.Process == ws.Process && w.ClassName == ws.ClassName && w.Info.Title == ws.Title)
                        ?? _windows.FirstOrDefault(w => !used.Contains(w.Handle) && w.Info.Process == ws.Process && w.ClassName == ws.ClassName);
            if (match == null) continue;
            _bound[key] = match;
            used.Add(match.Handle);
            Log.Info($"Window bound {key} -> {match.Info.Process} \"{match.Info.Title}\"");
        }
    }

    // first run: primary on
    void EnsureDefaults()
    {
        var s = _settings.Value;
        if (s.Monitors.Count > 0 || s.Windows.Count > 0) return;
        var primary = _monitors.FirstOrDefault(m => m.Info.Primary) ?? _monitors.FirstOrDefault();
        if (primary == null) return;
        EnableMonitor(primary.Info.Id, true);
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

    // null while SteamVR is down
    public bool? SteamVrRegistered { get; private set; }

    // Steam updates can drop the registration
    void SyncManifest()
    {
        try
        {
            var installed = Manifest.IsRegistered && Manifest.AutoLaunch;
            var want = _settings.Value.SteamVrAutostart;
            if (want == null && installed)
            {
                _settings.Value.SteamVrAutostart = true;
                _settings.MarkDirty();
            }
            else if (want == true && !installed)
                Log.Info($"SteamVR registration restored: {Manifest.Register()}");
            else if (installed && Manifest.Stale())
                Log.Info($"SteamVR manifest refreshed: {Manifest.Register()}");
            SteamVrRegistered = Manifest.IsRegistered;
            if (SteamVrRegistered == true) Manifest.Identify();
        }
        catch (Exception ex) { Log.Error("SteamVR registration", ex); }
    }

    public void ToggleManifest(Action<string> done) => Post(() =>
    {
        if (!_vr.Running)
        {
            done("SteamVR is not running");
            return;
        }
        var on = SteamVrRegistered != true;
        var result = on ? Manifest.Register() : Manifest.Unregister();
        if (result == "ok")
        {
            _settings.Value.SteamVrAutostart = on;
            _settings.MarkDirty();
        }
        SteamVrRegistered = Manifest.IsRegistered;
        done(result == "ok" ? (on ? "Registered in SteamVR, starts with it" : "Removed from SteamVR autostart") : result);
    });

    void Teardown()
    {
        _windowSurface?.Dispose();
        _windowSurface = null;
        _windowTarget?.Dispose();
        _windowTarget = null;
        _dashboard?.Dispose();
        _dashboard = null;
        StopKeyboard();
        _toastOverlay?.Dispose();
        _toastOverlay = null;
        _udp?.Dispose();
        _udp = null;
        _pc?.Dispose();
        _pc = null;
        _watch?.Dispose();
        _watch = null;
        StopRoom();
        _interaction?.Dispose();
        _interaction = null;
        _vrInput = null;
        _targets.Clear();
        _overlays?.Dispose();
        _overlays = null;
        _vr.Dispose();
        SteamVrRegistered = null;
        _dev?.Dispose();
        _dev = null;
    }

    public void Dispose()
    {
        _mouse?.Dispose();
        _slime.Dispose();
        Stop();
        _thread?.Join(3000);
    }
}

// loop timing to log
sealed class LoopPerf
{
    const int PeriodMs = 15000;
    long _from = Environment.TickCount64;
    int _loops, _frames = -1;
    readonly Dictionary<string, int> _per = new();
    double _sum, _max, _mark;
    readonly Dictionary<string, double> _peak = new();
    public int Late;

    public void Begin(double now) => _mark = now;

    double _lastStart, _lastWork, _lastWait;
    string _lastPeak = "";

    // loop stall over 60 ms
    public void Gap(double now)
    {
        var gap = now - _lastStart;
        if (_lastStart > 0 && gap > 60)
            Log.Info($"Hitch: {gap:0} ms between frames, work {_lastWork:0.0} ms ({_lastPeak}), wait {_lastWait:0.0} ms");
        _lastStart = now;
    }

    public void Waited(double ms) => _lastWait = ms;

    // worst time per section
    public void Mark(string name, double now)
    {
        var d = now - _mark;
        _mark = now;
        if (d > 5) _lastPeak = $"{name} {d:0.0}";
        if (d > _peak.GetValueOrDefault(name)) _peak[name] = d;
    }

    public void Work(double ms)
    {
        _lastWork = ms;
        _loops++;
        _sum += ms;
        if (ms > _max) _max = ms;
    }

    public void Tick(OverlayManager? overlays, Contracts.VrStats vr, float hz)
    {
        var now = Environment.TickCount64;
        if (now - _from < PeriodMs) return;
        var frames = overlays?.Overlays.Sum(o => o.Frames) ?? 0;
        var sec = (now - _from) / 1000.0;
        // copies per overlay
        var parts = new List<string>();
        foreach (var o in overlays?.Overlays ?? Array.Empty<MirrorOverlay>())
        {
            if (_per.TryGetValue(o.Id, out var was) && o.Frames >= was) parts.Add($"{o.Id} {(o.Frames - was) / sec:0}");
            _per[o.Id] = o.Frames;
        }
        if (_frames >= 0 && frames >= _frames)
            Log.Info($"Perf: loop {_loops / sec:0}/s, work avg {_sum / Math.Max(1, _loops):0.0} ms max {_max:0.0} ms, late {Late}, copies {(frames - _frames) / sec:0}/s ({string.Join(", ", parts)}), hmd {hz:0} Hz, game {vr.AppFps:0} fps gpu {vr.GpuMs:0.0} ms reproj {vr.ReprojectionPct:0.#}% dropped {vr.DroppedPerSec}/s{Peaks()}");
        _frames = frames;
        _from = now;
        _loops = Late = 0;
        _sum = _max = 0;
        _peak.Clear();
    }

    string Peaks()
    {
        var slow = _peak.Where(p => p.Value >= 4).OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value:0.0}");
        var text = string.Join(", ", slow);
        return text.Length > 0 ? $", peaks {text} ms" : "";
    }
}
