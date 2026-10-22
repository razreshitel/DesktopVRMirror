using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Gfx;

sealed class OverlayTexture : IDisposable
{
    readonly D3DDevice _dev;
    public ID3D11Texture2D? Texture { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    public OverlayTexture(D3DDevice dev) => _dev = dev;

    public bool Ensure(int width, int height)
    {
        if (Texture != null && width == Width && height == Height) return false;
        Texture?.Dispose();
        Width = width;
        Height = height;
        Texture = _dev.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
            MiscFlags = ResourceOptionFlags.Shared,
        });
        return true;
    }

    public void Dispose() => Texture?.Dispose();
}
