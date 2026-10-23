using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Monitor;

// PC + VR stats, history, battery merge, warnings
sealed class PcMonitor : IDisposable
{
    const int HistoryLen = 60;

    readonly SystemSampler _sys = new();
    readonly NvmlSampler _nvml = new();
    readonly PicoLogBattery _pico = new();
    readonly AdbBattery _adb = new();
    readonly Dictionary<string, float[]> _hist = new();
    readonly Dictionary<BatteryDevice, int> _warned = new();
    long _nextSample, _nextBattery, _fpsLowSince;
    IReadOnlyList<BatteryInfo> _picoBatteries = Array.Empty<BatteryInfo>();

    public PcStats Stats { get; private set; } = PcStats.Empty;
    public StatsHistory History { get; private set; } = StatsHistory.Empty;
    public event Action<Toast>? Toast;
    public AdbState Adb => _adb.State;

    public PcMonitor()
    {
        foreach (var k in new[] { HistoryKeys.Cpu, HistoryKeys.Ram, HistoryKeys.Gpu, HistoryKeys.Vram, HistoryKeys.GpuTemp, HistoryKeys.Fps, HistoryKeys.Reproj })
            _hist[k] = Enumerable.Repeat(float.NaN, HistoryLen).ToArray();
    }

    public void Tick(VrStats vr, MonitorSettings settings)
    {
        var now = Environment.TickCount64;
        if (now >= _nextBattery)
        {
            _nextBattery = now + 10000;
            _picoBatteries = _pico.Read();
        }
        // adb only while the Pico log has no headset
        _adb.Tick(settings.AdbBattery && _picoBatteries.All(b => b.Device != BatteryDevice.Hmd), settings.AdbPath);
        if (now < _nextSample) return;
        _nextSample = now + 1000;

        var cpu = _sys.CpuPct();
        var (ramUsed, ramTotal) = _sys.Ram();
        var (gpu, vramUsed, vramTotal, temp, power) = _nvml.Read();
        Stats = new PcStats(cpu, ramUsed, ramTotal, gpu, vramUsed, vramTotal, temp, power, _nvml.Name);

        Push(HistoryKeys.Cpu, cpu);
        Push(HistoryKeys.Ram, ramTotal > 0 ? 100f * ramUsed / ramTotal : float.NaN);
        Push(HistoryKeys.Gpu, gpu);
        Push(HistoryKeys.Vram, vramTotal > 0 ? 100f * vramUsed / vramTotal : float.NaN);
        Push(HistoryKeys.GpuTemp, temp);
        Push(HistoryKeys.Fps, vr.AppFps > 0 ? vr.AppFps : float.NaN);
        Push(HistoryKeys.Reproj, vr.AppFps > 0 ? vr.ReprojectionPct : float.NaN);
        History = new StatsHistory(_hist.ToDictionary(kv => kv.Key, kv => (float[])kv.Value.Clone()));

        if (settings.FpsDropToast) CheckFps(vr, now);
    }

    void Push(string key, float v)
    {
        var a = _hist[key];
        Array.Copy(a, 1, a, 0, a.Length - 1);
        a[^1] = v;
    }

    // OpenVR first, Pico log for the rest
    public IReadOnlyList<BatteryInfo> MergeBatteries(IReadOnlyList<BatteryInfo> openVr, MonitorSettings settings)
    {
        var list = openVr.ToList();
        foreach (var b in _picoBatteries)
            if (list.All(x => x.Device != b.Device)) list.Add(b);
        if (_adb.Current is { } hmd && list.All(x => x.Device != BatteryDevice.Hmd)) list.Add(hmd);
        if (settings.BatteryToasts) CheckBatteries(list, settings);
        return list;
    }

    void CheckBatteries(List<BatteryInfo> list, MonitorSettings s)
    {
        foreach (var b in list)
        {
            if (b.Device == BatteryDevice.Hmd ? !s.HmdBatteryToasts : !s.ControllerBatteryToasts) continue;
            var pct = (int)MathF.Round(b.Percent * 100);
            var level = pct <= s.BatteryCriticalPct ? 2 : pct <= s.BatteryWarnPct ? 1 : 0;
            var prev = _warned.GetValueOrDefault(b.Device);
            if (b.Charging || level == 0)
            {
                // re-arm after charging
                if (pct > s.BatteryWarnPct + 5 || b.Charging) _warned.Remove(b.Device);
                continue;
            }
            if (level <= prev) continue;
            _warned[b.Device] = level;
            var who = b.Device switch
            {
                BatteryDevice.Hmd => "Шлем",
                BatteryDevice.LeftController => "Левый контроллер",
                BatteryDevice.RightController => "Правый контроллер",
                _ => b.Name,
            };
            Toast?.Invoke(new Toast(0, $"{who}: {pct}%", level == 2 ? "Почти разряжен" : "Низкий заряд",
                level == 2 ? ToastLevel.Bad : ToastLevel.Warn, DateTime.Now.AddSeconds(6)) { Icon = "battery", Source = "monitor" });
        }
    }

    void CheckFps(VrStats vr, long now)
    {
        if (vr.DisplayHz <= 0 || vr.AppFps <= 0) return;
        if (vr.AppFps >= vr.DisplayHz * 0.9f)
        {
            _fpsLowSince = 0;
            return;
        }
        if (_fpsLowSince == 0) _fpsLowSince = now;
        else if (_fpsLowSince > 0 && now - _fpsLowSince > 5000)
        {
            // once per drop
            _fpsLowSince = -1;
            Toast?.Invoke(new Toast(0, $"FPS {vr.AppFps:0} из {vr.DisplayHz:0}", "Игра не успевает за частотой шлема",
                ToastLevel.Warn, DateTime.Now.AddSeconds(5)) { Icon = "fps", Source = "monitor" });
        }
    }

    public void Dispose()
    {
        _sys.Dispose();
        _nvml.Dispose();
    }
}
