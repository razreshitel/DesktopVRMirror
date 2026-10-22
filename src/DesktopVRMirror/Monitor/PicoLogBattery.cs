using System.Text;
using System.Text.Json;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Monitor;

// Pico Connect writes battery events to its SDK log every 30 s
sealed class PicoLogBattery
{
    static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PICO Connect", "logs", "pico_connect_sdk.log");
    const string Marker = "DeviceBatteryVolumesEvent";
    const int TailBytes = 256 * 1024;

    long _pos = -1;
    DateTime _at;
    IReadOnlyList<BatteryInfo> _last = Array.Empty<BatteryInfo>();

    public bool Available => File.Exists(LogPath);

    // stale data is dropped after 90 s
    public IReadOnlyList<BatteryInfo> Read()
    {
        try { Poll(); }
        catch (Exception ex) { Log.Warn($"Pico log: {ex.Message}"); }
        return DateTime.Now - _at > TimeSpan.FromSeconds(90) ? Array.Empty<BatteryInfo>() : _last;
    }

    void Poll()
    {
        if (!File.Exists(LogPath)) return;
        using var fs = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = fs.Length;
        // first run or rotated
        if (_pos < 0 || len < _pos) _pos = Math.Max(0, len - TailBytes);
        if (len == _pos) return;
        fs.Position = _pos;
        var buf = new byte[len - _pos];
        var n = fs.Read(buf, 0, buf.Length);
        _pos += n;
        var text = Encoding.UTF8.GetString(buf, 0, n);
        var i = text.LastIndexOf(Marker, StringComparison.Ordinal);
        if (i < 0) return;
        var line = text[i..];
        var nl = line.IndexOf('\n');
        if (nl > 0) line = line[..nl];
        Parse(line);
    }

    void Parse(string line)
    {
        var j = line.IndexOf("json_str=", StringComparison.Ordinal);
        if (j < 0) return;
        var start = line.IndexOf('{', j);
        if (start < 0) return;
        int depth = 0, end = -1;
        for (int k = start; k < line.Length; k++)
        {
            if (line[k] == '{') depth++;
            else if (line[k] == '}' && --depth == 0) { end = k; break; }
        }
        if (end < 0) return;
        using var doc = JsonDocument.Parse(line[start..(end + 1)]);
        var list = new List<BatteryInfo>();
        foreach (var d in doc.RootElement.GetProperty("device_battery_volume").EnumerateArray())
        {
            if (d.TryGetProperty("active", out var act) && !act.GetBoolean()) continue;
            var type = d.GetProperty("device_type").GetString();
            var pct = d.GetProperty("battery_percent").GetInt32() / 100f;
            var side = d.TryGetProperty("hand_side", out var hs) ? hs.GetString() : null;
            var (dev, name) = type switch
            {
                "kDeviceTypeHead" => (BatteryDevice.Hmd, "Шлем"),
                "kDeviceTypeHandController" when side == "kSideLeft" => (BatteryDevice.LeftController, "Левый"),
                "kDeviceTypeHandController" when side == "kSideRight" => (BatteryDevice.RightController, "Правый"),
                _ => (BatteryDevice.Tracker, "Трекер"),
            };
            list.Add(new BatteryInfo(dev, name, pct, false, BatterySource.PicoLog, DateTime.Now));
        }
        _last = list;
        _at = DateTime.Now;
    }
}
