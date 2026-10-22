using System.Runtime.InteropServices;

namespace DesktopVRMirror.Monitor;

// CPU via PDH, RAM via GlobalMemoryStatusEx
sealed class SystemSampler : IDisposable
{
    const uint PdhFmtDouble = 0x200, PdhFmtNoCap100 = 0x8000;
    const string CpuPath = @"\Processor Information(_Total)\% Processor Utility";

    [StructLayout(LayoutKind.Sequential)]
    struct PDH_FMT_COUNTERVALUE { public uint CStatus; public int Pad; public double Value; }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    readonly IntPtr _query, _cpu;
    readonly bool _ok;

    public SystemSampler()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) return;
        _ok = PdhAddEnglishCounterW(_query, CpuPath, IntPtr.Zero, out _cpu) == 0;
        if (!_ok) Log.Warn("PDH CPU counter not available");
        PdhCollectQueryData(_query);
    }

    public float CpuPct()
    {
        if (!_ok) return float.NaN;
        PdhCollectQueryData(_query);
        if (PdhGetFormattedCounterValue(_cpu, PdhFmtDouble | PdhFmtNoCap100, out _, out var v) != 0 || v.CStatus > 1) return float.NaN;
        return (float)Math.Clamp(v.Value, 0, 100);
    }

    public (float usedGb, float totalGb) Ram()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return (float.NaN, float.NaN);
        const float gb = 1024f * 1024f * 1024f;
        return ((m.ullTotalPhys - m.ullAvailPhys) / gb, m.ullTotalPhys / gb);
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
    }
}
