using System.Numerics;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Windows.Graphics.DirectX.Direct3D11;

namespace DesktopVRMirror.Vr;

sealed class MirrorOverlay : IDisposable
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required SourceKind Source { get; init; }
    public required string SourceId { get; init; }
    public required OverlaySettings S { get; init; }
    public required Overlay Overlay { get; init; }
    public required OverlayTexture Texture { get; init; }
    public WgcCapture? Capture { get; set; }
    public IntPtr SourceHandle { get; set; }
    public bool Dirty = true;
    public bool AppliedCursor;
    public int Frames;

    public void Dispose()
    {
        Capture?.Dispose();
        Overlay.Dispose();
        Texture.Dispose();
    }
}

sealed class OverlayManager : IDisposable
{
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

    public MirrorOverlay? Get(string id) => _overlays.GetValueOrDefault(id);

    // match overlays to settings
    public void Sync(Settings s, IReadOnlyList<MonitorSource.Monitor> monitors)
    {
        var wanted = new HashSet<string>();
        foreach (var mon in monitors)
        {
            if (!s.Monitors.TryGetValue(mon.Info.Id, out var os) || !os.Enabled) continue;
            var id = MonitorOverlayId(mon.Info.Id);
            wanted.Add(id);
            if (_overlays.TryGetValue(id, out var o) && o.SourceHandle == mon.Handle && o.Capture is { Closed: false }) continue;
            if (o != null) Remove(id);
            if (_retryAt.TryGetValue(id, out var at) && Environment.TickCount64 < at) continue;
            try
            {
                _overlays[id] = CreateMonitor(id, mon, os);
                _retryAt.Remove(id);
            }
            catch (Exception ex)
            {
                Log.Error($"Monitor overlay {mon.Info.Name}", ex);
                _retryAt[id] = Environment.TickCount64 + 10000;
            }
        }
        foreach (var id in _overlays.Keys.Where(k => !wanted.Contains(k)).ToList()) Remove(id);
    }

    MirrorOverlay CreateMonitor(string id, MonitorSource.Monitor mon, OverlaySettings os)
    {
        var o = new MirrorOverlay
        {
            Id = id,
            Title = mon.Info.Name,
            Source = SourceKind.Monitor,
            SourceId = mon.Info.Id,
            S = os,
            Overlay = new Overlay("dvrm." + id, "DesktopVRMirror " + mon.Info.Name),
            Texture = new OverlayTexture(_dev),
            Capture = new WgcCapture(_winrtDevice, WgcInterop.ForMonitor(mon.Handle), os.Cursor),
            SourceHandle = mon.Handle,
            AppliedCursor = os.Cursor,
        };
        Log.Info($"Monitor overlay {mon.Info.Name} {mon.Info.Width}x{mon.Info.Height}");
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

    void Apply(MirrorOverlay o)
    {
        var s = o.S;
        o.Overlay.WidthMeters = s.Width;
        o.Overlay.Alpha = s.Alpha;
        o.Overlay.Curvature = s.Curvature;
        o.Overlay.SetCrop(s.Crop.U0, s.Crop.V0, s.Crop.U1, s.Crop.V1);
        o.Overlay.SetWorldTransform(s.Transform);
        if (o.Capture != null && o.AppliedCursor != s.Cursor)
        {
            o.Capture.Cursor = s.Cursor;
            o.AppliedCursor = s.Cursor;
        }
        o.Overlay.Visible = s.Enabled && o.Texture.Texture != null;
        o.Dirty = false;
    }

    public void Update()
    {
        var ctx = _dev.Context;
        foreach (var o in _overlays.Values)
        {
            if (o.Dirty) Apply(o);
            if (o.Capture == null) continue;
            using var frame = o.Capture.TryGetFrame();
            if (frame == null) continue;

            var resized = o.Texture.Ensure(frame.Width, frame.Height);
            var box = new Vortice.Mathematics.Box(0, 0, 0, frame.Width, frame.Height, 1);
            ctx.CopySubresourceRegion(o.Texture.Texture!, 0, 0, 0, 0, frame.Texture, 0, box);
            o.Overlay.SetTexture(o.Texture.Texture!.NativePointer);
            o.Frames++;
            if (resized)
            {
                Log.Info($"{o.Id} texture {frame.Width}x{frame.Height}");
                o.Dirty = true;
            }
        }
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

    // mirror desktop layout around primary
    public static (Matrix4x4 transform, float width) ForMonitor(MonitorInfo mon, MonitorInfo primary, float primaryWidth)
    {
        var mpp = primaryWidth / primary.Width;
        var dx = (mon.X + mon.Width / 2f) - (primary.X + primary.Width / 2f);
        var dy = (mon.Y + mon.Height / 2f) - (primary.Y + primary.Height / 2f);
        var pos = Front + new Vector3(dx * mpp * 1.03f, -dy * mpp * 1.03f, 0);
        return (Matrix4x4.CreateTranslation(pos), mon.Width * mpp);
    }
}
