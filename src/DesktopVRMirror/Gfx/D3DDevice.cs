using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace DesktopVRMirror.Gfx;

sealed class D3DDevice : IDisposable
{
    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public string AdapterName { get; }

    public D3DDevice(int adapterIndex)
    {
        using var factory = CreateDXGIFactory1<IDXGIFactory1>();
        var adapter = PickAdapter(factory, adapterIndex);
        AdapterName = adapter.Description1.Description;

        D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
            out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
        adapter.Dispose();
        Device = device!;
        Context = context!;

        using var mt = Device.QueryInterface<ID3D11Multithread>();
        mt.SetMultithreadProtected(true);
    }

    static IDXGIAdapter1 PickAdapter(IDXGIFactory1 factory, int index)
    {
        if (index >= 0 && factory.EnumAdapters1((uint)index, out var a).Success) return a!;

        // most VRAM wins
        IDXGIAdapter1? best = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var cur).Success; i++)
        {
            if ((cur!.Description1.Flags & AdapterFlags.Software) != 0 ||
                (best != null && Vram(cur) <= Vram(best)))
            {
                cur.Dispose();
                continue;
            }
            best?.Dispose();
            best = cur;
        }
        return best ?? throw new InvalidOperationException("No DXGI adapter");
    }

    static ulong Vram(IDXGIAdapter1 a) => (ulong)(nuint)a.Description1.DedicatedVideoMemory;

    public void Dispose()
    {
        Context.Dispose();
        Device.Dispose();
    }
}
