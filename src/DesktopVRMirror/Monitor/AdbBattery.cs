using System.Diagnostics;
using System.Text.RegularExpressions;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Monitor;

// headset battery via adb dumpsys, background
sealed class AdbBattery
{
    const int PollMs = 60000;

    long _nextAt;
    bool _busy;
    BatteryInfo? _last;

    public AdbState State { get; private set; } = AdbState.Off;

    // stale after 3 min
    public BatteryInfo? Current => _last is { } b && DateTime.Now - b.UpdatedAt < TimeSpan.FromMinutes(3) ? b : null;

    public void Tick(bool wanted, string? path)
    {
        if (!wanted)
        {
            State = AdbState.Off;
            _last = null;
            _nextAt = 0;
            return;
        }
        var now = Environment.TickCount64;
        if (_busy || now < _nextAt) return;
        _nextAt = now + PollMs;
        _busy = true;
        _ = Task.Run(() =>
        {
            try { Poll(path); }
            catch (Exception ex) { Log.Warn($"adb: {ex.Message}"); }
            finally { _busy = false; }
        });
    }

    void Poll(string? path)
    {
        var adb = Find(path);
        if (adb == null)
        {
            State = AdbState.NotFound;
            return;
        }
        var devices = Run(adb, "devices");
        string? serial = null;
        var unauthorized = false;
        foreach (var line in devices.Split('\n').Skip(1))
        {
            var parts = line.Trim().Split('\t');
            if (parts.Length < 2) continue;
            if (parts[1] == "device") { serial = parts[0]; break; }
            if (parts[1] == "unauthorized") unauthorized = true;
        }
        if (serial == null)
        {
            State = unauthorized ? AdbState.Unauthorized : AdbState.NoDevice;
            return;
        }
        var dump = Run(adb, $"-s {serial} shell dumpsys battery");
        var level = Regex.Match(dump, @"^\s*level:\s*(\d+)", RegexOptions.Multiline);
        if (!level.Success)
        {
            State = AdbState.NoDevice;
            return;
        }
        var status = Regex.Match(dump, @"^\s*status:\s*(\d+)", RegexOptions.Multiline);
        // 2 charging, 5 full
        var charging = status.Success && status.Groups[1].Value is "2" or "5";
        _last = new BatteryInfo(BatteryDevice.Hmd, "Шлем", int.Parse(level.Groups[1].Value) / 100f, charging, BatterySource.Adb, DateTime.Now);
        State = AdbState.Ok;
    }

    internal static string? Find(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            var p = Directory.Exists(path) ? Path.Combine(path, "adb.exe") : path;
            return File.Exists(p) ? p : null;
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var p = Path.Combine(dir.Trim().Trim('"'), "adb.exe");
                if (dir.Length > 0 && File.Exists(p)) return p;
            }
            catch (ArgumentException) { }
        }
        var sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe");
        return File.Exists(sdk) ? sdk : null;
    }

    static string Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(8000))
        {
            try { p.Kill(); } catch { }
            return "";
        }
        return output.Result;
    }
}
