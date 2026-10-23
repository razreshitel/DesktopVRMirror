using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Capture;

// monitor via Desktop Duplication, WGC fallback
sealed class DdaCapture : IFrameSource
{
    const int WaitTimeout = unchecked((int)0x887A0027);

    readonly ID3D11Device _device;
    readonly IntPtr _monitor;
    IDXGIOutputDuplication? _dup;
    long _retryAt;

    public bool Closed => false;
    // no cursor in duplication frames
    public bool Cursor { set { } }

    public DdaCapture(ID3D11Device device, IntPtr monitor)
    {
        _device = device;
        _monitor = monitor;
        Open();
    }

    void Open()
    {
        _dup?.Dispose();
        _dup = null;
        using var dxgi = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgi.GetAdapter();
        for (uint i = 0; adapter.EnumOutputs(i, out var output).Success; i++)
        {
            using (output)
            {
                if (output.Description.Monitor != _monitor) continue;
                using var o1 = output.QueryInterface<IDXGIOutput1>();
                _dup = o1.DuplicateOutput(_device);
                return;
            }
        }
        throw new InvalidOperationException("monitor output not found");
    }

    public CapturedFrame? TryGetFrame()
    {
        if (_dup == null)
        {
            if (Environment.TickCount64 < _retryAt) return null;
            try { Open(); }
            catch (Exception ex)
            {
                _retryAt = Environment.TickCount64 + 2000;
                Log.Warn($"Desktop duplication: {ex.Message}");
                return null;
            }
        }
        var dup = _dup!;
        var r = dup.AcquireNextFrame(0, out var info, out var res);
        if (r.Code == WaitTimeout) return null;
        if (r.Failure)
        {
            // access lost: mode change, UAC
            dup.Dispose();
            _dup = null;
            _retryAt = Environment.TickCount64 + 500;
            return null;
        }
        if (info.LastPresentTime == 0)
        {
            res.Dispose();
            dup.ReleaseFrame();
            return null;
        }
        var tex = res.QueryInterface<ID3D11Texture2D>();
        res.Dispose();
        var d = tex.Description;
        return new CapturedFrame(tex, (int)d.Width, (int)d.Height, () =>
        {
            try { dup.ReleaseFrame(); } catch { }
        });
    }

    public void Dispose()
    {
        _dup?.Dispose();
        _dup = null;
    }
}
