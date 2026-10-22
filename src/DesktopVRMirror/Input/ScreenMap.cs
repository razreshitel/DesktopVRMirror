using System.Runtime.InteropServices;
using DesktopVRMirror.Contracts;
using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

// overlay UV to screen pixels
static class ScreenMap
{
    public static bool SourceRect(SourceKind kind, IntPtr handle, out RECT r)
    {
        r = default;
        if (kind == SourceKind.Monitor)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(handle, ref mi)) return false;
            r = mi.rcMonitor;
            return true;
        }
        if (DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<RECT>()) == 0) return true;
        return GetWindowRect(handle, out r);
    }

    // uv: top-left origin, already cropped
    public static (int x, int y) ToScreen(RECT r, float u, float v) =>
        (r.L + (int)(Math.Clamp(u, 0, 0.9999f) * (r.R - r.L)), r.T + (int)(Math.Clamp(v, 0, 0.9999f) * (r.B - r.T)));
}
