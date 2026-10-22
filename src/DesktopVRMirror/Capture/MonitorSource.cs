using System.Runtime.InteropServices;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Capture;

static class MonitorSource
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFOEX info);

    public sealed record Monitor(IntPtr Handle, MonitorInfo Info);

    public static List<Monitor> Enumerate()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
            {
                var r = mi.rcMonitor;
                var name = mi.szDevice.TrimStart('\\', '.');
                list.Add(new Monitor(h, new MonitorInfo(mi.szDevice, name, r.L, r.T, r.R - r.L, r.B - r.T, (mi.dwFlags & 1) != 0)));
            }
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Info.Primary).ThenBy(m => m.Info.X).ToList();
    }
}
