using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Valve.VR;
using Vortice.Direct3D11;

namespace DesktopVRMirror.Vr;

// head-locked toast stack
sealed class ToastOverlay : IDisposable
{
    public const int Width = 900, Height = 420;

    readonly Overlay _overlay;
    readonly ImGuiSurface _surface;
    readonly OverlayTexture _tex;
    readonly ID3D11RenderTargetView _rtv;
    bool _shown;
    long _lastRender;

    public ToastOverlay(D3DDevice dev, IUiFrontend ui)
    {
        _overlay = new Overlay("dvrm.toast", "DesktopVRMirror toasts");
        _overlay.SortOrder = 250;
        _overlay.WidthMeters = 0.6f;
        _overlay.SetDeviceTransform(OpenVR.k_unTrackedDeviceIndex_Hmd, Matrix4x4.CreateTranslation(0, -0.18f, -1.1f));
        _tex = new OverlayTexture(dev);
        _tex.Ensure(Width, Height);
        _rtv = dev.Device.CreateRenderTargetView(_tex.Texture!);
        _surface = new ImGuiSurface(dev, ui, UiSurfaceKind.Toast);
    }

    public void Update(IBackend backend, bool any)
    {
        if (!any)
        {
            if (_shown)
            {
                _overlay.Visible = false;
                _shown = false;
            }
            return;
        }
        var now = Environment.TickCount64;
        if (now - _lastRender >= 33)
        {
            _lastRender = now;
            _surface.Render(backend, _rtv, Width, Height);
            _overlay.SetTexture(_tex.Texture!.NativePointer);
        }
        if (!_shown)
        {
            _overlay.Visible = true;
            _shown = true;
        }
    }

    public void Dispose()
    {
        _surface.Dispose();
        _rtv.Dispose();
        _tex.Dispose();
        _overlay.Dispose();
    }
}
