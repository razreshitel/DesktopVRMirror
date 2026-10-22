using System.Numerics;
using DesktopVRMirror.Capture;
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
    public required Overlay Overlay { get; init; }
    public required OverlayTexture Texture { get; init; }
    public WgcCapture? Capture { get; set; }

    public AnchorKind Anchor = AnchorKind.World;
    public bool Enabled = true;
    public float WidthMeters = 2f;
    public float Alpha = 1f;
    public float Curvature;
    public CropRect Crop = CropRect.Full;
    public bool Locked;
    public bool ClickThrough;
    public Matrix4x4 Transform = Matrix4x4.Identity;
    public int Frames;

    public OverlayView ToView(float fps) => new(Id, Title, Source, SourceId, Anchor, Enabled, Enabled && Texture.Texture != null,
        WidthMeters, Alpha, Curvature, Crop, Locked, ClickThrough, Texture.Width, Texture.Height, fps, true);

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
    readonly List<MirrorOverlay> _overlays = new();

    public IReadOnlyList<MirrorOverlay> Overlays => _overlays;

    public OverlayManager(D3DDevice dev)
    {
        _dev = dev;
        _winrtDevice = WgcInterop.CreateDevice(dev.Device);
    }

    public MirrorOverlay AddMonitor(MonitorSource.Monitor mon, Matrix4x4 transform, float width)
    {
        var id = "mon:" + mon.Info.Id;
        var o = new MirrorOverlay
        {
            Id = id,
            Title = mon.Info.Name,
            Source = SourceKind.Monitor,
            SourceId = mon.Info.Id,
            Overlay = new Overlay("dvrm." + id, "DesktopVRMirror " + mon.Info.Name),
            Texture = new OverlayTexture(_dev),
            Capture = new WgcCapture(_winrtDevice, WgcInterop.ForMonitor(mon.Handle), true),
            Transform = transform,
            WidthMeters = width,
        };
        Apply(o);
        _overlays.Add(o);
        Log.Info($"Monitor overlay {mon.Info.Name} {mon.Info.Width}x{mon.Info.Height}");
        return o;
    }

    public void Apply(MirrorOverlay o)
    {
        o.Overlay.WidthMeters = o.WidthMeters;
        o.Overlay.Alpha = o.Alpha;
        o.Overlay.Curvature = o.Curvature;
        o.Overlay.SetCrop(o.Crop.U0, o.Crop.V0, o.Crop.U1, o.Crop.V1);
        o.Overlay.SetWorldTransform(o.Transform);
        o.Overlay.Visible = o.Enabled && o.Texture.Texture != null;
    }

    public void Update()
    {
        var ctx = _dev.Context;
        foreach (var o in _overlays)
        {
            if (!o.Enabled || o.Capture == null) continue;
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
                o.Overlay.Visible = o.Enabled;
            }
        }
    }

    public void Dispose()
    {
        foreach (var o in _overlays) o.Dispose();
        _overlays.Clear();
    }
}
