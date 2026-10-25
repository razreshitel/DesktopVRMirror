using System.Numerics;
using System.Runtime.InteropServices;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Valve.VR;
using Windows.Graphics.DirectX.Direct3D11;

namespace DesktopVRMirror.Vr;

sealed class MirrorOverlay : IDisposable
{
    public required string Id { get; init; }
    public required SourceKind Source { get; init; }
    public required string SourceId { get; init; }
    public required OverlaySettings S { get; init; }
    public required Overlay Overlay { get; init; }
    public required OverlayTexture Texture { get; init; }
    public string Title { get; set; } = "";
    public IFrameSource? Capture { get; set; }
    // empty frame recovery
    public int EmptyRuns;
    public bool Recreated;
    public bool? SwapToDda;
    public double NextCheckMs;
    public long DdaUntil;
    public IntPtr SourceHandle { get; set; }
    public bool Dirty = true;
    public int Frames;
    public double NextCopyMs;
    public bool Paused;
    public FrameCheck? Check;
    public bool Behind;

    public bool AppliedCursor;
    public uint AppliedDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
    public float Fade = 1f;
    public float AppliedAlpha = -1f;
    public float AppliedBrightness = 1f;
    public bool AppliedVisible;
    public bool? AppliedInteractive;

    public Matrix4x4? Grid;
    public float Gaze = 1f;

    // depth layer, higher is in front
    public int Layer;
    public float GridWidth;

    public AnchorKind Anchor => Grid != null ? AnchorKind.World : S.Anchor;
    public bool HasFrame => Texture.Texture != null;

    public void Dispose()
    {
        Capture?.Dispose();
        Check?.Dispose();
        Overlay.Dispose();
        Texture.Dispose();
    }
}

sealed class OverlayManager : IDisposable
{
    static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();
    const float FadeSeconds = 0.15f;

    // per layer, toward the viewer
    public const float LayerGap = 0.003f;
    public const uint WatchSortOrder = 10;
    const uint BaseSortOrder = 20;

    readonly D3DDevice _dev;
    readonly IDirect3DDevice _winrtDevice;
    readonly Dictionary<string, MirrorOverlay> _overlays = new();
    readonly Dictionary<string, long> _retryAt = new();

    public IReadOnlyCollection<MirrorOverlay> Overlays => _overlays.Values;

    public OverlayManager(D3DDevice dev)
    {
        _dev = dev;
        _winrtDevice = WgcInterop.CreateDevice(dev.Device);
    }

    public static string MonitorOverlayId(string monitorId) => "mon:" + monitorId;
    public static string WindowOverlayId(string key) => "win:" + key;

    public MirrorOverlay? Get(string id) => _overlays.GetValueOrDefault(id);

    // match overlays to settings
    public void Sync(Settings s, IReadOnlyList<MonitorSource.Monitor> monitors, IReadOnlyDictionary<string, WindowSource.Window> windows)
    {
        var wanted = new HashSet<string>();
        foreach (var mon in monitors)
        {
            if (!s.Monitors.TryGetValue(mon.Info.Id, out var os) || !os.Enabled) continue;
            var id = MonitorOverlayId(mon.Info.Id);
            wanted.Add(id);
            Ensure(id, mon.Handle, () => Create(id, SourceKind.Monitor, mon.Info.Id, mon.Info.Name, os,
                WgcInterop.ForMonitor(mon.Handle), mon.Handle));
        }
        foreach (var (key, ws) in s.Windows)
        {
            if (!ws.Enabled || !windows.TryGetValue(key, out var win)) continue;
            var id = WindowOverlayId(key);
            wanted.Add(id);
            Ensure(id, win.Handle, () => Create(id, SourceKind.Window, win.Info.Id, win.Info.Title, ws,
                WgcInterop.ForWindow(win.Handle), win.Handle));
            if (_overlays.TryGetValue(id, out var o)) o.Title = win.Info.Title;
        }
        foreach (var id in _overlays.Keys.Where(k => !wanted.Contains(k)).ToList()) Remove(id);
        AssignLayers();
    }

    // unique depth and draw order, no z-fighting
    void AssignLayers()
    {
        // newest enabled on top, watch below all
        int layer = 1;
        foreach (var o in _overlays.Values.OrderBy(x => x.S.Order).ThenBy(x => x.Id, StringComparer.Ordinal))
        {
            if (o.Layer != layer)
            {
                o.Layer = layer;
                o.Overlay.SortOrder = BaseSortOrder + (uint)layer;
                o.Dirty = true;
            }
            layer++;
        }
    }

    void Ensure(string id, IntPtr handle, Func<MirrorOverlay> create)
    {
        if (_overlays.TryGetValue(id, out var o) && o.SourceHandle == handle && o.Capture is { Closed: false }) return;
        if (o != null) Remove(id);
        if (_retryAt.TryGetValue(id, out var at) && Environment.TickCount64 < at) return;
        try
        {
            _overlays[id] = create();
            _retryAt.Remove(id);
        }
        catch (Exception ex)
        {
            Log.Error($"Overlay {id}", ex);
            _retryAt[id] = Environment.TickCount64 + 10000;
        }
    }

    MirrorOverlay Create(string id, SourceKind kind, string sourceId, string title, OverlaySettings os,
        Windows.Graphics.Capture.GraphicsCaptureItem item, IntPtr handle)
    {
        var o = new MirrorOverlay
        {
            Id = id,
            Source = kind,
            SourceId = sourceId,
            Title = title,
            S = os,
            Overlay = new Overlay("dvrm." + id, "DesktopVRMirror " + title),
            Texture = new OverlayTexture(_dev),
            Capture = new WgcCapture(_winrtDevice, item, Quality.ShowCursor),
            SourceHandle = handle,
            AppliedCursor = Quality.ShowCursor,
        };
        Log.Info($"Overlay created {id} ({title})");
        return o;
    }

    void Remove(string id)
    {
        if (!_overlays.Remove(id, out var o)) return;
        o.Dispose();
        Log.Info($"Overlay removed {id}");
    }

    public void MarkDirty(string id)
    {
        if (_overlays.TryGetValue(id, out var o)) o.Dirty = true;
    }

    public void MarkAllDirty()
    {
        foreach (var o in _overlays.Values) o.Dirty = true;
    }

    void Apply(MirrorOverlay o, Devices devices)
    {
        var s = o.S;
        o.Overlay.WidthMeters = o.Grid != null ? o.GridWidth : s.Width;
        o.Overlay.Curvature = s.Curvature;
        o.Overlay.SetCrop(s.Crop.U0, s.Crop.V0, s.Crop.U1, s.Crop.V1);
        var t = Matrix4x4.CreateTranslation(0, 0, LayerGap * o.Layer) * (o.Grid ?? s.Transform);
        if (o.Anchor == AnchorKind.World)
        {
            o.Overlay.SetWorldTransform(t);
            o.AppliedDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
        }
        else
        {
            var idx = devices.IndexFor(o.Anchor);
            if (idx != OpenVR.k_unTrackedDeviceIndexInvalid) o.Overlay.SetDeviceTransform(idx, t);
            o.AppliedDevice = idx;
        }
        o.AppliedAlpha = -1f;
        o.Dirty = false;
    }

    public QualitySettings Quality = QualitySettings.Default;

    // dims windows, e.g. while UAC waits
    public float Brightness = 1f;
    float _brightness = 1f;
    public float DisplayHz = 90f;

    public void Update(Devices devices, float dt, bool allClickThrough, bool allHidden)
    {
        devices.TryHmd(out var hmd);
        var ctx = _dev.Context;
        _brightness += (Brightness - _brightness) * Math.Min(1f, dt * 5f);
        if (MathF.Abs(_brightness - Brightness) < 0.01f) _brightness = Brightness;
        foreach (var o in _overlays.Values)
        {
            if (o.Anchor != AnchorKind.World && devices.IndexFor(o.Anchor) != o.AppliedDevice) o.Dirty = true;
            if (o.Dirty) Apply(o, devices);

            if (o.Capture != null && o.AppliedCursor != Quality.ShowCursor)
            {
                o.Capture.Cursor = Quality.ShowCursor;
                o.AppliedCursor = Quality.ShowCursor;
            }
            UpdateInput(o, allClickThrough);
            o.Behind = Behind(o, hmd);
            CopyFrame(o, ctx, allHidden, !o.Behind && InView(o, devices, hmd));
            UpdateVisibility(o, devices, hmd, dt, allHidden);
        }
    }

    // out of view: slow capture
    const double OffViewIntervalMs = 200;
    const float ViewHalfAngleDeg = 65f;

    // viewer behind world overlay
    static bool Behind(MirrorOverlay o, Matrix4x4 hmd)
    {
        if (o.Anchor != AnchorKind.World) return false;
        var world = o.Grid ?? o.S.Transform;
        var normal = new Vector3(world.M31, world.M32, world.M33);
        return Vector3.Dot(normal, hmd.Translation - world.Translation) < 0;
    }

    static bool InView(MirrorOverlay o, Devices devices, Matrix4x4 hmd)
    {
        Matrix4x4 world;
        if (o.Anchor == AnchorKind.World) world = o.Grid ?? o.S.Transform;
        else if (devices.TryPose(devices.IndexFor(o.Anchor), out var dev)) world = o.S.Transform * dev;
        else return true;
        var fwd = -new Vector3(hmd.M31, hmd.M32, hmd.M33);
        var dir = world.Translation - hmd.Translation;
        var dist = dir.Length();
        var radius = (o.Grid != null ? o.GridWidth : o.S.Width) * 0.6f;
        if (dist <= radius || fwd.LengthSquared() < 1e-6f) return true;
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(dir / dist, Vector3.Normalize(fwd)), -1f, 1f));
        return angle - MathF.Asin(radius / dist) < ViewHalfAngleDeg * MathF.PI / 180f;
    }

    void CopyFrame(MirrorOverlay o, Vortice.Direct3D11.ID3D11DeviceContext ctx, bool allHidden, bool inView)
    {
        if (o.Capture is DdaCapture && Environment.TickCount64 >= o.DdaUntil) o.SwapToDda = false;
        if (o.SwapToDda is { } dda) SwapCapture(o, dda);
        if (o.Capture == null) return;
        // not pulling frames stalls the capture
        var invisible = allHidden || o.S.Hidden || !o.S.Enabled || o.Fade <= 0.01f;
        o.Paused = Quality.PauseHidden && o.HasFrame && invisible;
        if (o.Paused) return;
        // due-time schedule, no throttle at or above loop rate
        var now = System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var limit = Quality.CaptureFps > 0 && Quality.CaptureFps < DisplayHz - 0.5f;
        var slow = !inView && o.HasFrame;
        if ((limit || slow) && now < o.NextCopyMs) return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        using var frame = o.Capture.TryGetFrame();
        if (frame == null) return;
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (slow) o.NextCopyMs = now + OffViewIntervalMs;
        else if (limit)
        {
            var interval = 1000.0 / Quality.CaptureFps;
            o.NextCopyMs = Math.Max(o.NextCopyMs + interval, now - interval);
        }
        var resized = o.Texture.Ensure(frame.Width, frame.Height, Quality.Mipmaps);
        var box = new Vortice.Mathematics.Box(0, 0, 0, frame.Width, frame.Height, 1);
        ctx.CopySubresourceRegion(o.Texture.Texture!, 0, 0, 0, 0, frame.Texture, 0, box);
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (o.Texture.Mips) o.Texture.GenerateMips();
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        o.Overlay.SetTexture(o.Texture.Texture!.NativePointer);
        var t4 = System.Diagnostics.Stopwatch.GetTimestamp();
        double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (Ms(t0, t4) > 10)
            Log.Info($"Slow capture {o.Id}: get {Ms(t0, t1):0.0}, copy {Ms(t1, t2):0.0}, mips {Ms(t2, t3):0.0}, set {Ms(t3, t4):0.0} ms");
        o.Frames++;
        if (resized) Log.Info($"{o.Id} texture {frame.Width}x{frame.Height}");
        if (o.Source == SourceKind.Monitor && o.Capture is WgcCapture) WatchEmpty(o, now);
    }

    // WGC sometimes yields blank monitor frames
    void WatchEmpty(MirrorOverlay o, double now)
    {
        var check = o.Check ??= new FrameCheck(_dev.Device, _dev.Context);
        // async readback, no GPU stall
        var empty = check.TryResult();
        if (empty == null)
        {
            if (!check.Pending && now >= o.NextCheckMs)
            {
                o.NextCheckMs = now + 1000;
                check.Request(o.Texture.Texture!, o.Texture.Width, o.Texture.Height);
            }
            return;
        }
        if (empty == false)
        {
            o.EmptyRuns = 0;
            o.Recreated = false;
            return;
        }
        if (++o.EmptyRuns < 3) return;
        o.EmptyRuns = 0;
        o.SwapToDda = o.Recreated;
    }

    // recreate WGC, then fall back to duplication
    void SwapCapture(MirrorOverlay o, bool dda)
    {
        o.SwapToDda = null;
        o.Capture?.Dispose();
        o.Capture = null;
        try
        {
            if (dda)
            {
                o.Capture = new DdaCapture(_dev.Device, o.SourceHandle);
                o.DdaUntil = Environment.TickCount64 + 60000;
            }
            else
            {
                o.Capture = new WgcCapture(_winrtDevice, WgcInterop.ForMonitor(o.SourceHandle), Quality.ShowCursor);
                o.Recreated = true;
            }
            o.AppliedCursor = Quality.ShowCursor;
            Log.Info($"{o.Id} blank frames, capture now {(dda ? "desktop duplication" : "recreated WGC")}");
        }
        catch (Exception ex) { Log.Error($"{o.Id} capture swap", ex); }
    }

    // built-in laser sees only interactive overlays
    static void UpdateInput(MirrorOverlay o, bool allClickThrough)
    {
        var interactive = !(o.S.ClickThrough || allClickThrough);
        if (o.AppliedInteractive != interactive)
        {
            OpenVR.Overlay.SetOverlayInputMethod(o.Overlay.Handle, interactive ? VROverlayInputMethod.Mouse : VROverlayInputMethod.None);
            o.AppliedInteractive = interactive;
        }
        var ev = new VREvent_t();
        while (OpenVR.Overlay.PollNextOverlayEvent(o.Overlay.Handle, ref ev, EventSize)) { }
    }

    void UpdateVisibility(MirrorOverlay o, Devices devices, Matrix4x4 hmd, float dt, bool hidden)
    {
        var anchor = o.Anchor;
        var idx = devices.IndexFor(anchor);
        var deviceOk = anchor == AnchorKind.World || devices.Valid(idx);

        float target = 1f;
        var isHand = anchor is AnchorKind.LeftHand or AnchorKind.RightHand;
        if (isHand && o.S.WristTurnOnly && deviceOk && devices.TryPose(idx, out var ctrl))
            target = Facing(o.Grid ?? o.S.Transform, ctrl, hmd, o.S.WristAngle) ? 1f : 0f;

        var step = dt / FadeSeconds;
        o.Fade = target > o.Fade ? MathF.Min(target, o.Fade + step) : MathF.Max(target, o.Fade - step);

        // gaze fade: full when looked at
        var gaze = 1f;
        if (o.S.GazeFade && devices.TryHmd(out var eye))
        {
            var fwd = -Vector3.Normalize(new Vector3(eye.M31, eye.M32, eye.M33));
            var world = anchor == AnchorKind.World ? o.Grid ?? o.S.Transform
                : devices.TryPose(idx, out var dp) ? o.S.Transform * dp : o.S.Transform;
            var dir = world.Translation - eye.Translation;
            var cos = dir.LengthSquared() > 1e-6f ? Vector3.Dot(Vector3.Normalize(dir), fwd) : 1f;
            // full within 20 deg, min past 45 deg
            var t = Math.Clamp((cos - 0.7071f) / (0.9397f - 0.7071f), 0f, 1f);
            var gazeTarget = o.S.GazeFadeMin + (1f - o.S.GazeFadeMin) * t * t * (3 - 2 * t);
            o.Gaze += (gazeTarget - o.Gaze) * Math.Min(1f, dt * 6f);
            gaze = o.Gaze;
        }
        var alpha = o.S.Alpha * o.Fade * gaze;
        var visible = !hidden && !o.S.Hidden && o.S.Enabled && o.HasFrame && deviceOk && o.Fade > 0.01f;
        // black back side
        var bright = o.Behind ? 0f : _brightness;
        if (MathF.Abs(bright - o.AppliedBrightness) > 0.005f)
        {
            o.Overlay.Brightness = bright;
            o.AppliedBrightness = bright;
        }
        if (MathF.Abs(alpha - o.AppliedAlpha) > 0.002f)
        {
            o.Overlay.Alpha = alpha;
            o.AppliedAlpha = alpha;
        }
        if (visible != o.AppliedVisible)
        {
            o.Overlay.Visible = visible;
            o.AppliedVisible = visible;
        }
    }

    // overlay front faces the HMD
    static bool Facing(Matrix4x4 rel, Matrix4x4 device, Matrix4x4 hmd, float maxAngleDeg)
    {
        var world = rel * device;
        var normal = Vector3.Normalize(new Vector3(world.M31, world.M32, world.M33));
        var toHmd = new Vector3(hmd.M41, hmd.M42, hmd.M43) - world.Translation;
        if (toHmd.LengthSquared() < 1e-6f) return true;
        var cos = Vector3.Dot(normal, Vector3.Normalize(toHmd));
        return cos >= MathF.Cos(maxAngleDeg * MathF.PI / 180f);
    }

    // current world pose of an overlay
    public static bool TryWorldPose(OverlaySettings s, Devices devices, out Matrix4x4 world)
    {
        world = s.Transform;
        if (s.Anchor == AnchorKind.World) return true;
        if (!devices.TryPose(devices.IndexFor(s.Anchor), out var dev)) return false;
        world = s.Transform * dev;
        return true;
    }

    public void Dispose()
    {
        foreach (var o in _overlays.Values) o.Dispose();
        _overlays.Clear();
    }
}

static class Placement
{
    public static readonly Vector3 Front = new(0, 1.4f, -2f);

    // new and reset windows
    public const float SpawnDistance = 1.5f;

    // mirror desktop layout around primary
    public static (Matrix4x4 transform, float width) ForMonitor(MonitorInfo mon, MonitorInfo primary, float primaryWidth)
    {
        var mpp = primaryWidth / primary.Width;
        var dx = (mon.X + mon.Width / 2f) - (primary.X + primary.Width / 2f);
        var dy = (mon.Y + mon.Height / 2f) - (primary.Y + primary.Height / 2f);
        var pos = Front + new Vector3(dx * mpp * 1.03f, -dy * mpp * 1.03f, 0);
        return (Matrix4x4.CreateTranslation(pos), mon.Width * mpp);
    }

    // facing the user at a distance
    public static Matrix4x4 InFront(Devices devices, float distance, float dropMeters = 0.1f)
    {
        if (!devices.TryHmdYawFrame(out var frame, out var fwd) || !devices.TryHmd(out var hmd))
            return Matrix4x4.CreateTranslation(Front);
        var rot = new Matrix4x4(frame.M11, frame.M12, frame.M13, 0, frame.M21, frame.M22, frame.M23, 0, frame.M31, frame.M32, frame.M33, 0, 0, 0, 0, 1);
        var pos = new Vector3(hmd.M41, hmd.M42 - dropMeters, hmd.M43) + fwd * distance;
        return rot * Matrix4x4.CreateTranslation(pos);
    }

    // grid in front of the user
    public static List<(Matrix4x4 t, float width)> Grid(Devices devices, IReadOnlyList<float> aspects)
    {
        var result = new List<(Matrix4x4, float)>();
        int n = aspects.Count;
        if (n == 0) return result;
        int cols = (int)MathF.Ceiling(MathF.Sqrt(n));
        int rows = (int)MathF.Ceiling(n / (float)cols);
        const float cell = 0.9f, gap = 0.08f;
        var center = InFront(devices, 1.6f, 0.15f);
        for (int i = 0; i < n; i++)
        {
            int c = i % cols, r = i / cols;
            var x = (c - (cols - 1) / 2f) * (cell + gap);
            var y = ((rows - 1) / 2f - r) * (cell * 0.62f + gap);
            var w = MathF.Min(cell, cell * 0.62f * aspects[i]);
            result.Add((Matrix4x4.CreateTranslation(x, y, 0) * center, w));
        }
        return result;
    }
}
