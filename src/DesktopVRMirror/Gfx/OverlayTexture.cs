using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Gfx;

sealed class OverlayTexture : IDisposable
{
    readonly D3DDevice _dev;
    ID3D11ShaderResourceView? _srv;
    public ID3D11Texture2D? Texture { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Mips { get; private set; }

    public OverlayTexture(D3DDevice dev) => _dev = dev;

    public bool Ensure(int width, int height, bool mips = false)
    {
        if (Texture != null && width == Width && height == Height && mips == Mips) return false;
        _srv?.Dispose();
        _srv = null;
        Texture?.Dispose();
        Width = width;
        Height = height;
        Mips = mips;
        Texture = _dev.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            // 0 = full chain
            MipLevels = mips ? 0u : 1u,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
            MiscFlags = ResourceOptionFlags.Shared | (mips ? ResourceOptionFlags.GenerateMips : 0),
        });
        if (mips) _srv = _dev.Device.CreateShaderResourceView(Texture);
        return true;
    }

    // after writing mip 0
    public void GenerateMips()
    {
        if (_srv != null) _dev.Context.GenerateMips(_srv);
    }

    public void Dispose()
    {
        _srv?.Dispose();
        Texture?.Dispose();
    }
}
