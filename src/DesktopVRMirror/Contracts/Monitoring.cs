namespace DesktopVRMirror.Contracts;

// NaN = not available
public sealed record PcStats(
    float CpuPct,
    float RamUsedGb,
    float RamTotalGb,
    float GpuPct,
    float VramUsedGb,
    float VramTotalGb,
    float GpuTempC,
    float GpuPowerW,
    string GpuName)
{
    public static readonly PcStats Empty = new(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, "");
}

public static class HistoryKeys
{
    public const string Cpu = "cpu", Ram = "ram", Gpu = "gpu", Vram = "vram", GpuTemp = "gputemp", Fps = "fps", Reproj = "reproj";
}

// last 60 s, one sample per second, oldest first
public sealed record StatsHistory(IReadOnlyDictionary<string, float[]> Series)
{
    public static readonly StatsHistory Empty = new(new Dictionary<string, float[]>());
}

public sealed record MonitorSettings(
    bool BatteryToasts,
    int BatteryWarnPct,
    int BatteryCriticalPct,
    bool FpsDropToast)
{
    // per device kind, under BatteryToasts
    public bool HmdBatteryToasts { get; init; } = true;
    public bool ControllerBatteryToasts { get; init; } = true;
    public bool TrackerBatteryToasts { get; init; } = true;

    // headset battery over adb when the Pico log is silent
    public bool AdbBattery { get; init; } = true;

    // null: auto (PATH, Android SDK)
    public string? AdbPath { get; init; }

    public static readonly MonitorSettings Default = new(true, 20, 10, false);
}

public enum ToastLevel { Info, Warn, Bad }

public sealed record Toast(
    long Id,
    string Title,
    string Text,
    ToastLevel Level,
    DateTime ExpiresAt)
{
    // icon name or null
    public string? Icon { get; init; }
    public string? Source { get; init; }

    // sender's picture, e.g. XSO base64 icon
    public ImageData? Image { get; init; }
}

public enum AdbState { Off, NotFound, NoDevice, Unauthorized, Ok }
