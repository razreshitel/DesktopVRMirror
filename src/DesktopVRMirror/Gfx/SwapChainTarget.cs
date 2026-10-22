using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Gfx;

sealed class SwapChainTarget : IDisposable
{
    readonly D3DDevice _dev;
    readonly IDXGISwapChain1 _swap;
    ID3D11RenderTargetView? _rtv;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public SwapChainTarget(D3DDevice dev, IntPtr hwnd, int width, int height)
    {
        _dev = dev;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        using var dxgiDev = dev.Device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDev.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        _swap = factory.CreateSwapChainForHwnd(dev.Device, hwnd, new SwapChainDescription1
        {
            Width = (uint)Width,
            Height = (uint)Height,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore,
        });
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
    }

    public ID3D11RenderTargetView Begin(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width != Width || height != Height)
        {
            _rtv?.Dispose();
            _rtv = null;
            _dev.Context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
            _dev.Context.Flush();
            _swap.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None).CheckError();
            Width = width;
            Height = height;
        }
        if (_rtv == null)
        {
            using var back = _swap.GetBuffer<ID3D11Texture2D>(0);
            _rtv = _dev.Device.CreateRenderTargetView(back);
        }
        return _rtv;
    }

    public void Present() => _swap.Present(0, PresentFlags.None);

    public void Dispose()
    {
        _rtv?.Dispose();
        _swap.Dispose();
    }
}
