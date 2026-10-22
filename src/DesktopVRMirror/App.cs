using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

sealed class App : IDisposable
{
    readonly OpenVrRuntime _vr = new();
    readonly ConcurrentQueue<Action> _queue = new();
    readonly ManualResetEventSlim _stop = new();
    D3DDevice? _dev;
    OverlayManager? _overlays;
    Thread? _thread;
    readonly Dictionary<string, (int frames, long ticks, float fps)> _fps = new();

    public ActionRegistry Actions { get; } = new();
    public volatile AppState State = AppState.Empty;
    public event Action? Exited;

    public void Start()
    {
        Actions.Register(new ActionInfo(ActionIds.Quit, "Quit", "power", Stop));
        _vr.QuitRequested += Stop;
        _thread = new Thread(Loop) { Name = "VR", IsBackground = true };
        _thread.Start();
    }

    // run on VR thread
    public void Post(Action a) => _queue.Enqueue(a);

    public void Stop() => _stop.Set();

    void Loop()
    {
        try
        {
            while (!_stop.IsSet)
            {
                if (!_vr.Running)
                {
                    if (!Connect())
                    {
                        Publish(VrConnection.Connecting);
                        _stop.Wait(5000);
                        continue;
                    }
                }

                while (_queue.TryDequeue(out var a))
                {
                    try { a(); }
                    catch (Exception ex) { Log.Error("Queued action", ex); }
                }

                _vr.PollEvents();
                if (_stop.IsSet) break;
                _overlays!.Update();
                Publish(VrConnection.Connected);

                var sw = Stopwatch.StartNew();
                _vr.WaitFrame(50);
                if (sw.ElapsedMilliseconds < 2) _stop.Wait(5);
            }
        }
        catch (Exception ex)
        {
            Log.Error("VR loop crashed", ex);
        }
        finally
        {
            Teardown();
            Exited?.Invoke();
        }
    }

    bool Connect()
    {
        if (!_vr.TryInit())
        {
            Log.Warn($"OpenVR init: {_vr.LastError}");
            return false;
        }
        _dev = new D3DDevice(_vr.AdapterIndex);
        Log.Info($"D3D11 on {_dev.AdapterName} (vr adapter {_vr.AdapterIndex})");
        _overlays = new OverlayManager(_dev);

        var mons = MonitorSource.Enumerate();
        var primary = mons.FirstOrDefault();
        if (primary != null)
        {
            var t = VrMath.Pose(new Vector3(0, 1.4f, -2f), Quaternion.Identity);
            _overlays.AddMonitor(primary, t, 2f);
        }
        return true;
    }

    void Publish(VrConnection conn)
    {
        var now = Stopwatch.GetTimestamp();
        var views = new List<OverlayView>();
        if (_overlays != null)
        {
            foreach (var o in _overlays.Overlays)
            {
                var (frames, ticks, fps) = _fps.GetValueOrDefault(o.Id);
                if (ticks == 0) ticks = now;
                var dt = (now - ticks) / (double)Stopwatch.Frequency;
                if (dt >= 1)
                {
                    fps = (float)((o.Frames - frames) / dt);
                    frames = o.Frames;
                    ticks = now;
                }
                _fps[o.Id] = (frames, ticks, fps);
                views.Add(o.ToView(fps));
            }
        }
        var vr = _vr.Running
            ? new VrStatus(conn, null, _vr.HmdPresent, _vr.DisplayHz)
            : new VrStatus(conn, _vr.LastError, false, 0);
        State = State with
        {
            Overlays = views,
            Monitors = MonitorCache(),
            Vr = vr,
        };
    }

    IReadOnlyList<MonitorInfo>? _monitors;
    long _monitorsAt;

    IReadOnlyList<MonitorInfo> MonitorCache()
    {
        var now = Environment.TickCount64;
        if (_monitors == null || now - _monitorsAt > 2000)
        {
            _monitors = MonitorSource.Enumerate().Select(m => m.Info).ToList();
            _monitorsAt = now;
        }
        return _monitors;
    }

    public void RegisterManifest(Action<string> done) => Post(() => done(Manifest.Register()));
    public void UnregisterManifest(Action<string> done) => Post(() => done(Manifest.Unregister()));

    void Teardown()
    {
        _overlays?.Dispose();
        _overlays = null;
        _dev?.Dispose();
        _dev = null;
        _vr.Dispose();
    }

    public void Dispose()
    {
        Stop();
        _thread?.Join(3000);
    }
}
