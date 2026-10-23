using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DesktopVRMirror.Capture;

// detects fully transparent frames
sealed class FrameCheck : IDisposable
{
    const int Block = 8, Spots = 5;
    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _ctx;
    ID3D11Texture2D? _staging;

    public FrameCheck(ID3D11Device device, ID3D11DeviceContext ctx)
    {
        _device = device;
        _ctx = ctx;
    }

    // center and four quadrants
    public unsafe bool IsEmpty(ID3D11Texture2D tex, int w, int h)
    {
        if (w < Block * 4 || h < Block * 4) return false;
        _staging ??= _device.CreateTexture2D(new Texture2DDescription
        {
            Width = Block * Spots,
            Height = Block,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
        var spots = new (int X, int Y)[] { (w / 2, h / 2), (w / 4, h / 4), (w * 3 / 4, h / 4), (w / 4, h * 3 / 4), (w * 3 / 4, h * 3 / 4) };
        for (int i = 0; i < Spots; i++)
        {
            var (x, y) = spots[i];
            _ctx.CopySubresourceRegion(_staging, 0, (uint)(i * Block), 0, 0, tex, 0, new Box(x, y, 0, x + Block, y + Block, 1));
        }
        var map = _ctx.Map(_staging, 0, MapMode.Read);
        try
        {
            for (int y = 0; y < Block; y++)
            {
                var row = (byte*)map.DataPointer + (long)y * map.RowPitch;
                for (int x = 0; x < Block * Spots; x++)
                    if (row[x * 4 + 3] != 0) return false;
            }
            return true;
        }
        finally { _ctx.Unmap(_staging, 0); }
    }

    public void Dispose() => _staging?.Dispose();
}
