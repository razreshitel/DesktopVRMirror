using System.Runtime.InteropServices;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Hexa.NET.ImGui;
using Valve.VR;
using Vortice.Direct3D11;

namespace DesktopVRMirror.Vr;

// dashboard tab with the settings UI
sealed class DashboardPanel : IDisposable
{
    public const int Width = 1280, Height = 800;
    public const string Key = "dvrm.dashboard";
    static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();

    readonly ulong _main, _thumb;
    readonly ImGuiSurface _surface;
    readonly OverlayTexture _tex;
    readonly ID3D11RenderTargetView _rtv;
    bool _keyboard;
    long _lastRender;

    public DashboardPanel(D3DDevice dev, IUiFrontend ui)
    {
        Overlay.Check(OpenVR.Overlay.CreateDashboardOverlay(Key, "DesktopVRMirror", ref _main, ref _thumb), "CreateDashboardOverlay");
        OpenVR.Overlay.SetOverlayWidthInMeters(_main, 2.2f);
        OpenVR.Overlay.SetOverlayInputMethod(_main, VROverlayInputMethod.Mouse);
        var scale = new HmdVector2_t { v0 = Width, v1 = Height };
        OpenVR.Overlay.SetOverlayMouseScale(_main, ref scale);
        OpenVR.Overlay.SetOverlayFlag(_main, VROverlayFlags.SendVRSmoothScrollEvents, true);
        var icon = Icons.DashboardIconPath();
        var iconErr = OpenVR.Overlay.SetOverlayFromFile(_thumb, icon);
        Log.Info($"Dashboard icon {icon}: {iconErr}");

        _tex = new OverlayTexture(dev);
        _tex.Ensure(Width, Height);
        _rtv = dev.Device.CreateRenderTargetView(_tex.Texture!);
        _surface = new ImGuiSurface(dev, ui, UiSurfaceKind.Dashboard);
    }

    public void Update(IBackend backend)
    {
        var ev = new VREvent_t();
        while (OpenVR.Overlay.PollNextOverlayEvent(_main, ref ev, EventSize)) Handle(ev);

        if (!OpenVR.Overlay.IsOverlayVisible(_main))
        {
            if (_keyboard) HideKeyboard();
            return;
        }

        // 60 fps cap
        var now = Environment.TickCount64;
        if (now - _lastRender < 15) return;
        _lastRender = now;

        _surface.Render(backend, _rtv, Width, Height);
        var t = new Texture_t { handle = _tex.Texture!.NativePointer, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
        OpenVR.Overlay.SetOverlayTexture(_main, ref t);

        if (_surface.WantTextInput && !_keyboard)
        {
            var err = OpenVR.Overlay.ShowKeyboardForOverlay(_main, (int)EGamepadTextInputMode.k_EGamepadTextInputModeNormal,
                (int)EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine, (uint)EKeyboardFlags.KeyboardFlag_Minimal, "", 256, "", 0);
            _keyboard = err == EVROverlayError.None;
        }
        else if (!_surface.WantTextInput && _keyboard) HideKeyboard();
    }

    void HideKeyboard()
    {
        OpenVR.Overlay.HideKeyboard();
        _keyboard = false;
    }

    void Handle(VREvent_t ev)
    {
        switch ((EVREventType)ev.eventType)
        {
            case EVREventType.VREvent_MouseMove:
                _surface.Post(new UiMouseMove(ev.data.mouse.x, Height - ev.data.mouse.y));
                break;
            case EVREventType.VREvent_MouseButtonDown:
            case EVREventType.VREvent_MouseButtonUp:
                var down = (EVREventType)ev.eventType == EVREventType.VREvent_MouseButtonDown;
                var b = (EVRMouseButton)ev.data.mouse.button switch
                {
                    EVRMouseButton.Left => 0,
                    EVRMouseButton.Right => 1,
                    EVRMouseButton.Middle => 2,
                    _ => -1,
                };
                if (b >= 0) _surface.Post(new UiMouseButton(b, down));
                break;
            case EVREventType.VREvent_ScrollSmooth:
            case EVREventType.VREvent_ScrollDiscrete:
                _surface.Post(new UiWheel(ev.data.scroll.xdelta, ev.data.scroll.ydelta));
                break;
            case EVREventType.VREvent_FocusLeave:
                _surface.Post(new UiMouseLeave());
                break;
            case EVREventType.VREvent_KeyboardCharInput:
                foreach (var c in ev.data.keyboard.cNewInput)
                {
                    if (c == '\0') break;
                    if (c == '\b') Tap(ImGuiKey.Backspace);
                    else if (c == '\n' || c == '\r') Tap(ImGuiKey.Enter);
                    else _surface.Post(new UiChar(c));
                }
                break;
            case EVREventType.VREvent_KeyboardClosed:
                _keyboard = false;
                break;
        }
    }

    void Tap(ImGuiKey k)
    {
        _surface.Post(new UiKey(k, true));
        _surface.Post(new UiKey(k, false));
    }

    public void Dispose()
    {
        _surface.Dispose();
        _rtv.Dispose();
        _tex.Dispose();
        if (OpenVR.Overlay != null)
        {
            OpenVR.Overlay.DestroyOverlay(_main);
            OpenVR.Overlay.DestroyOverlay(_thumb);
        }
    }
}

static class Icons
{
    // fallback icon if asset missing
    public static string DashboardIconPath()
    {
        var asset = Path.Combine(Paths.AppDir, "assets", "icons", "dashboard.png");
        if (File.Exists(asset)) return asset;
        var gen = Path.Combine(Paths.LocalDir, "dashboard-icon.png");
        if (File.Exists(gen)) return gen;
        using var bmp = new Bitmap(256, 256);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            using var pen = new Pen(Color.FromArgb(255, 90, 160, 255), 14);
            g.DrawRectangle(pen, 40, 60, 176, 110);
            g.DrawLine(pen, 128, 170, 128, 200);
            g.DrawLine(pen, 84, 204, 172, 204);
        }
        bmp.Save(gen, System.Drawing.Imaging.ImageFormat.Png);
        return gen;
    }
}
