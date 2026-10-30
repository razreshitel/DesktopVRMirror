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
    Task<Sample>? _job;

    sealed record Sample(float Cpu, float RamUsed, float RamTotal, (float pct, float vramUsedGb, float vramTotalGb, float tempC, float powerW) Gpu, IReadOnlyList<BatteryInfo>? Pico);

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
        if (_job is { IsCompleted: true } job)
        {
            _job = null;
            if (job.IsCompletedSuccessfully) Apply(job.Result, vr, settings, now);
            else Log.Warn($"PC stats: {job.Exception?.InnerException?.Message}");
        }
        // adb only while the Pico log has no headset
        _adb.Tick(settings.AdbBattery && _picoBatteries.All(b => b.Device != BatteryDevice.Hmd), settings.AdbPath);
        if (now < _nextSample || _job != null) return;
        _nextSample = now + 1000;
        var battery = now >= _nextBattery;
        if (battery) _nextBattery = now + 10000;
        // off the VR thread
        _job = Task.Run(() =>
        {
            var cpu = _sys.CpuPct();
            var (ramUsed, ramTotal) = _sys.Ram();
            return new Sample(cpu, ramUsed, ramTotal, _nvml.Read(), battery ? _pico.Read() : null);
        });
    }

    void Apply(Sample x, VrStats vr, MonitorSettings settings, long now)
    {
        if (x.Pico != null) _picoBatteries = x.Pico;
        var (gpu, vramUsed, vramTotal, temp, power) = x.Gpu;
        Stats = new PcStats(x.Cpu, x.RamUsed, x.RamTotal, gpu, vramUsed, vramTotal, temp, power, _nvml.Name);

        Push(HistoryKeys.Cpu, x.Cpu);
        Push(HistoryKeys.Ram, x.RamTotal > 0 ? 100f * x.RamUsed / x.RamTotal : float.NaN);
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
    // slime: SteamVR trackers toasted from SlimeVR
    public IReadOnlyList<BatteryInfo> MergeBatteries(IReadOnlyList<BatteryInfo> openVr, MonitorSettings settings, bool slime = false)
    {
        var list = openVr.ToList();
        foreach (var b in _picoBatteries)
            if (list.All(x => x.Device != b.Device)) list.Add(b);
        if (_adb.Current is { } hmd && list.All(x => x.Device != BatteryDevice.Hmd)) list.Add(hmd);
        if (settings.BatteryToasts) CheckBatteries(slime ? list.Where(b => b.Device != BatteryDevice.Tracker).ToList() : list, settings);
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
        try { _job?.Wait(2000); } catch { }
        _sys.Dispose();
        _nvml.Dispose();
    }
}
