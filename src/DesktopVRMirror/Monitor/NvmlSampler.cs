using System.Runtime.InteropServices;
using System.Text;

namespace DesktopVRMirror.Monitor;

// NVIDIA GPU via nvml.dll from the driver
sealed class NvmlSampler : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong Total, Free, Used; }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int Init();
    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] static extern int Shutdown();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] static extern int GetCount(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int GetHandle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")] static extern int GetName(IntPtr device, byte[] name, uint length);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] static extern int GetUtilization(IntPtr device, out Utilization u);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int GetMemory(IntPtr device, out Memory m);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] static extern int GetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] static extern int GetPower(IntPtr device, out uint milliwatts);

    readonly IntPtr _dev;
    public bool Ok { get; }
    public string Name { get; } = "";

    public NvmlSampler()
    {
        try
        {
            if (Init() != 0 || GetCount(out var n) != 0 || n == 0 || GetHandle(0, out _dev) != 0) return;
            var buf = new byte[96];
            if (GetName(_dev, buf, (uint)buf.Length) == 0) Name = Encoding.ASCII.GetString(buf).TrimEnd('\0');
            Ok = true;
            Log.Info($"NVML ready: {Name}");
        }
        catch (DllNotFoundException)
        {
            Log.Info("NVML not found, GPU stats unavailable");
        }
        catch (Exception ex)
        {
            Log.Warn($"NVML: {ex.Message}");
        }
    }

    public (float pct, float vramUsedGb, float vramTotalGb, float tempC, float powerW) Read()
    {
        if (!Ok) return (float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
        const float gb = 1024f * 1024f * 1024f;
        var pct = GetUtilization(_dev, out var u) == 0 ? u.Gpu : float.NaN;
        var (used, total) = GetMemory(_dev, out var m) == 0 ? (m.Used / gb, m.Total / gb) : (float.NaN, float.NaN);
        var temp = GetTemperature(_dev, 0, out var t) == 0 ? t : float.NaN;
        var power = GetPower(_dev, out var mw) == 0 ? mw / 1000f : float.NaN;
        return (pct, used, total, temp, power);
    }

    public void Dispose()
    {
        if (Ok) Shutdown();
    }
}
