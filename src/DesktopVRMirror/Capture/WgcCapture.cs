using Vortice.Direct3D11;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace DesktopVRMirror.Capture;

// frames from a capture backend
interface IFrameSource : IDisposable
{
    bool Closed { get; }
    bool Cursor { set; }
    CapturedFrame? TryGetFrame();
}

sealed class WgcCapture : IFrameSource
{
    static readonly bool HasBorderToggle =
        ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired");
    static readonly bool HasCursorToggle =
        ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled");

    readonly IDirect3DDevice _device;
    readonly GraphicsCaptureItem _item;
    readonly Direct3D11CaptureFramePool _pool;
    readonly GraphicsCaptureSession _session;
    SizeInt32 _poolSize;
    volatile bool _closed;

    public string Name => _item.DisplayName;
    public bool Closed => _closed;

    public WgcCapture(IDirect3DDevice device, GraphicsCaptureItem item, bool cursor)
    {
        _device = device;
        _item = item;
        _poolSize = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
        _session = _pool.CreateCaptureSession(item);
        if (HasBorderToggle)
        {
            try { _session.IsBorderRequired = false; }
            catch (Exception ex) { Log.Warn($"IsBorderRequired: {ex.Message}"); }
        }
        if (HasCursorToggle) _session.IsCursorCaptureEnabled = cursor;
        _item.Closed += (_, _) => _closed = true;
        _session.StartCapture();
    }

    public bool Cursor
    {
        set { if (HasCursorToggle) _session.IsCursorCaptureEnabled = value; }
    }

    // latest frame or null
    public CapturedFrame? TryGetFrame()
    {
        Direct3D11CaptureFrame? last = null;
        while (_pool.TryGetNextFrame() is { } f)
        {
            last?.Dispose();
            last = f;
        }
        if (last == null) return null;

        var size = last.ContentSize;
        if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
        {
            _poolSize = size;
            _pool.Recreate(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        }
        return new CapturedFrame(WgcInterop.GetTexture(last.Surface), size.Width, size.Height, last.Dispose);
    }

    public void Dispose()
    {
        _session.Dispose();
        _pool.Dispose();
    }
}

sealed class CapturedFrame : IDisposable
{
    readonly Action? _release;
    public ID3D11Texture2D Texture { get; }
    public int Width { get; }
    public int Height { get; }

    public CapturedFrame(ID3D11Texture2D tex, int w, int h, Action? release)
    {
        _release = release;
        Texture = tex;
        Width = w;
        Height = h;
    }

    public void Dispose()
    {
        Texture.Dispose();
        _release?.Invoke();
    }
}
