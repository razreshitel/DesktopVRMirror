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
    // capture closed while hidden
    public bool Suspended;
    public double HiddenSinceMs = -1;
    public FrameCheck? Check;
    // opaque panel behind
    public Overlay? Back;
    public bool BackVisible;

    public bool AppliedCursor;
    public uint AppliedDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
    public float Fade = 1f;
    public float AppliedAlpha = -1f;
    public float AppliedBrightness = 1f;
    public bool AppliedVisible;
    public bool? AppliedInteractive;

    public Matrix4x4? Grid;
    public float Gaze = 1f;

    // submitted mip, far = smaller
    public int Lod, SubmittedLod;
    public OverlayTexture? Reduced;

    // depth layer, higher is in front
    public int Layer;
    public float GridWidth;

    public AnchorKind Anchor => Grid != null ? AnchorKind.World : S.Anchor;
    public bool HasFrame => Texture.Texture != null;

    public void Dispose()
    {
        Capture?.Dispose();
        Check?.Dispose();
        Back?.Dispose();
        Overlay.Dispose();
        Texture.Dispose();
        Reduced?.Dispose();
    }
}

sealed class OverlayManager : IDisposable
{
    static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();
    const float FadeSeconds = 0.15f;
    const double SuspendAfterMs = 2000;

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
        if (_overlays.TryGetValue(id, out var o) && o.SourceHandle == handle && (o.Suspended || o.Capture is { Closed: false })) return;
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

    // grabbed: apply this frame
    public void ApplyNow(string id, Devices devices)
    {
        if (_overlays.TryGetValue(id, out var o) && o.Dirty) Apply(o, devices);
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
        ApplyBack(o, t);
        o.AppliedAlpha = -1f;
        o.Dirty = false;
    }

    public static readonly byte[] BackPixels = { 0x1E, 0x1F, 0x24, 0xFF };

    // back faces away, front culls it
    static void ApplyBack(MirrorOverlay o, Matrix4x4 front)
    {
        if (o.Anchor != AnchorKind.World || !o.HasFrame)
        {
            if (o.Back != null)
            {
                o.Back.Dispose();
                o.Back = null;
                o.BackVisible = false;
            }
            return;
        }
        if (o.Back == null)
        {
            o.Back = new Overlay("dvrm.back." + o.Id, "DesktopVRMirror back " + o.Id);
            o.Back.SetRaw(BackPixels, 1, 1);
            OpenVR.Overlay.SetOverlayInputMethod(o.Back.Handle, VROverlayInputMethod.None);
        }
        var c = o.S.Crop;
        var w = o.Texture.Width * MathF.Max(0.01f, c.U1 - c.U0);
        var h = o.Texture.Height * MathF.Max(0.01f, c.V1 - c.V0);
        o.Back.TexelAspect = w / h;
        o.Back.WidthMeters = o.Grid != null ? o.GridWidth : o.S.Width;
        o.Back.SortOrder = BaseSortOrder + (uint)o.Layer;
        o.Back.SetWorldTransform(Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, -0.001f) * front);
    }

    public QualitySettings Quality = QualitySettings.Default;

    // dims windows, e.g. while UAC waits
    public float Brightness = 1f;
    float _brightness = 1f;
    public float DisplayHz = 90f;

    public void Update(Devices devices, float dt, bool allClickThrough, bool allHidden)
    {
        var hmdOk = devices.TryHmd(out var hmd);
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
            UpdateLod(o, devices, hmdOk ? hmd : null);
            CopyFrame(o, ctx, allHidden);
            UpdateVisibility(o, devices, hmd, dt, allHidden);
        }
    }

    void CopyFrame(MirrorOverlay o, Vortice.Direct3D11.ID3D11DeviceContext ctx, bool allHidden)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var invisible = allHidden || o.S.Hidden || !o.S.Enabled || o.Fade <= 0.01f;
        o.Paused = Quality.PauseHidden && o.HasFrame && invisible;
        if (o.Paused)
        {
            if (o.HiddenSinceMs < 0) o.HiddenSinceMs = now;
            if (!o.Suspended && o.Capture != null && now - o.HiddenSinceMs > SuspendAfterMs) Suspend(o);
            return;
        }
        o.HiddenSinceMs = -1;
        if (o.Suspended) Resume(o);
        if (o.Capture is DdaCapture && Environment.TickCount64 >= o.DdaUntil) o.SwapToDda = false;
        if (o.SwapToDda is { } dda) SwapCapture(o, dda);
        if (o.Capture == null) return;
        // due-time schedule, no throttle at or above loop rate
        var limit = Quality.CaptureFps > 0 && Quality.CaptureFps < DisplayHz - 0.5f;
        if (limit && now < o.NextCopyMs) return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        using var frame = o.Capture.TryGetFrame();
        if (frame == null)
        {
            // static source, distance changed
            if (o.HasFrame && o.SubmittedLod != o.Lod && (o.Lod == 0 || o.Texture.Mips)) o.Overlay.SetTexture(Submit(o, ctx));
            return;
        }
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (limit)
        {
            var interval = 1000.0 / Quality.CaptureFps;
            o.NextCopyMs = Math.Max(o.NextCopyMs + interval, now - interval);
        }
        var resized = o.Texture.Ensure(frame.Width, frame.Height, Quality.Mipmaps || o.Lod > 0);
        var box = new Vortice.Mathematics.Box(0, 0, 0, frame.Width, frame.Height, 1);
        ctx.CopySubresourceRegion(o.Texture.Texture!, 0, 0, 0, 0, frame.Texture, 0, box);
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (o.Texture.Mips) o.Texture.GenerateMips();
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        o.Overlay.SetTexture(Submit(o, ctx));
        var t4 = System.Diagnostics.Stopwatch.GetTimestamp();
        double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (Ms(t0, t4) > 10)
            Log.Info($"Slow capture {o.Id}: get {Ms(t0, t1):0.0}, copy {Ms(t1, t2):0.0}, mips {Ms(t2, t3):0.0}, set {Ms(t3, t4):0.0} ms");
        o.Frames++;
        if (resized)
        {
            Log.Info($"{o.Id} texture {frame.Width}x{frame.Height}");
            o.Dirty = true;
        }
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

    // stop the capture session
    static void Suspend(MirrorOverlay o)
    {
        o.Capture?.Dispose();
        o.Capture = null;
        o.Suspended = true;
        Log.Info($"{o.Id} hidden, capture stopped");
    }

    void Resume(MirrorOverlay o)
    {
        o.Suspended = false;
        try
        {
            if (Environment.TickCount64 < o.DdaUntil && o.Source == SourceKind.Monitor)
                o.Capture = new DdaCapture(_dev.Device, o.SourceHandle);
            else
            {
                var item = o.Source == SourceKind.Monitor ? WgcInterop.ForMonitor(o.SourceHandle) : WgcInterop.ForWindow(o.SourceHandle);
                o.Capture = new WgcCapture(_winrtDevice, item, Quality.ShowCursor);
            }
            o.AppliedCursor = Quality.ShowCursor;
            Log.Info($"{o.Id} shown, capture started");
        }
        catch (Exception ex) { Log.Error($"{o.Id} capture resume", ex); }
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
        if (MathF.Abs(_brightness - o.AppliedBrightness) > 0.005f)
        {
            o.Overlay.Brightness = _brightness;
            o.AppliedBrightness = _brightness;
        }
        if (MathF.Abs(alpha - o.AppliedAlpha) > 0.002f)
        {
            o.Overlay.Alpha = alpha;
            if (o.Back != null) o.Back.Alpha = alpha;
            o.AppliedAlpha = alpha;
        }
        if (visible != o.AppliedVisible)
        {
            o.Overlay.Visible = visible;
            o.AppliedVisible = visible;
        }
        if (o.Back != null && visible != o.BackVisible)
        {
            o.Back.Visible = visible;
            o.BackVisible = visible;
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
    // eye pixels per radian
    float _pxPerRad;
    // texture px per eye px
    const float MaxTexelRatio = 1.5f;

    float PxPerRad()
    {
        if (_pxPerRad > 0) return _pxPerRad;
        uint w = 0, h = 0;
        OpenVR.System.GetRecommendedRenderTargetSize(ref w, ref h);
        float l = 0, r = 0, t = 0, b = 0;
        OpenVR.System.GetProjectionRaw(EVREye.Eye_Left, ref l, ref r, ref t, ref b);
        if (w > 0 && r > l)
        {
            _pxPerRad = w / (r - l);
            Log.Info($"Overlay lod: eye {w}x{h}, {_pxPerRad:0} px/rad");
        }
        return _pxPerRad;
    }

    // far: submit a smaller mip, SteamVR 2.19 mips are broken
    void UpdateLod(MirrorOverlay o, Devices devices, Matrix4x4? hmd)
    {
        if (hmd is not { } eye || !o.HasFrame || o.Texture.Width == 0) return;
        var ppr = PxPerRad();
        if (ppr <= 0) return;
        Matrix4x4 world;
        if (o.Grid is { } g) world = g;
        else if (!TryWorldPose(o.S, devices, out world)) return;
        var width = o.Grid != null ? o.GridWidth : o.S.Width;
        var d = Vector3.Distance(world.Translation, eye.Translation) + width / 2;
        var screen = width * ppr / MathF.Max(d, 0.05f);
        var c = o.S.Crop;
        var tex = o.Texture.Width * MathF.Max(0.01f, c.U1 - c.U0);
        var raw = MathF.Log2(tex / (screen * MaxTexelRatio));
        var max = Math.Max(0, (int)MathF.Log2(Math.Min(o.Texture.Width, o.Texture.Height)) - 3);
        var need = Math.Clamp((int)MathF.Ceiling(raw), 0, max);
        // shrink at once, grow with margin
        if (need > o.Lod || (need < o.Lod && raw < o.Lod - 1.25f))
        {
            Log.Info($"{o.Id} lod {o.Lod} -> {need} ({d:0.0} m)");
            o.Lod = need;
        }
    }

    IntPtr Submit(MirrorOverlay o, Vortice.Direct3D11.ID3D11DeviceContext ctx)
    {
        var k = o.Texture.Mips ? o.Lod : 0;
        o.SubmittedLod = k;
        if (k == 0) return o.Texture.Texture!.NativePointer;
        int w = Math.Max(1, o.Texture.Width >> k), h = Math.Max(1, o.Texture.Height >> k);
        o.Reduced ??= new OverlayTexture(_dev);
        o.Reduced.Ensure(w, h);
        ctx.CopySubresourceRegion(o.Reduced.Texture!, 0, 0, 0, 0, o.Texture.Texture!, (uint)k, null);
        return o.Reduced.Texture!.NativePointer;
    }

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
