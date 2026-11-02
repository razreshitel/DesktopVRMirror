using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Monitor;

// headset battery via adb dumpsys, background
// TCP only, no child processes
sealed class AdbBattery
{
    const int PollMs = 60000;
    const int Port = 5037;
    const int IoTimeoutMs = 5000;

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
        if (!ServerUp())
        {
            var adb = Find(path);
            if (adb == null)
            {
                State = AdbState.NotFound;
                return;
            }
            if (!StartServerDetached(adb))
            {
                State = AdbState.NoDevice;
                return;
            }
        }
        var devices = Query("host:devices");
        string? serial = null;
        var unauthorized = false;
        foreach (var line in devices.Split('\n'))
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
        var dump = Shell(serial, "dumpsys battery");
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

    // one poll to file
    internal static int Probe(string outFile)
    {
        var a = new AdbBattery();
        var serverBefore = ServerUp();
        string error = "";
        try { a.Poll(null); }
        catch (Exception ex) { error = ex.Message; }
        var b = a._last;
        File.WriteAllText(outFile,
            $"server before: {serverBefore}\nserver after: {ServerUp()}\nstate: {a.State}\n" +
            $"battery: {(b == null ? "-" : $"{b.Percent:P0} charging={b.Charging}")}\nerror: {error}\n");
        return a.State == AdbState.Ok || a.State == AdbState.NoDevice ? 0 : 1;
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

    static TcpClient? Connect()
    {
        var c = new TcpClient { NoDelay = true, ReceiveTimeout = IoTimeoutMs, SendTimeout = IoTimeoutMs };
        try
        {
            if (c.ConnectAsync("127.0.0.1", Port).Wait(1000) && c.Connected) return c;
        }
        catch { }
        c.Dispose();
        return null;
    }

    static bool ServerUp()
    {
        using var c = Connect();
        return c != null;
    }

    // daemon outside SteamVR tree
    static bool StartServerDetached(string adb)
    {
        try
        {
            dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!)!;
            dynamic svc = locator.ConnectServer(".", "root\\cimv2");
            dynamic startup = svc.Get("Win32_ProcessStartup").SpawnInstance_();
            startup.ShowWindow = 0;
            dynamic cls = svc.Get("Win32_Process");
            dynamic args = cls.Methods_.Item("Create").InParameters.SpawnInstance_();
            args.CommandLine = $"\"{adb}\" start-server";
            args.CurrentDirectory = Path.GetDirectoryName(adb);
            args.ProcessStartupInformation = startup;
            dynamic result = cls.ExecMethod_("Create", args);
            int rc = result.ReturnValue;
            if (rc != 0)
            {
                Log.Warn($"adb: start-server via WMI failed, code {rc}");
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"adb: start-server via WMI: {ex.Message}");
            return false;
        }
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(500);
            if (ServerUp()) return true;
        }
        Log.Warn("adb: server did not come up");
        return false;
    }

    static void Send(NetworkStream s, string request)
    {
        var body = Encoding.UTF8.GetBytes(request);
        s.Write(Encoding.ASCII.GetBytes(body.Length.ToString("x4")));
        s.Write(body);
    }

    static byte[] ReadExact(NetworkStream s, int n)
    {
        var buf = new byte[n];
        s.ReadExactly(buf);
        return buf;
    }

    // OKAY or throw
    static void ExpectOkay(NetworkStream s)
    {
        var status = Encoding.ASCII.GetString(ReadExact(s, 4));
        if (status == "OKAY") return;
        var len = Convert.ToInt32(Encoding.ASCII.GetString(ReadExact(s, 4)), 16);
        throw new IOException($"adb server: {Encoding.UTF8.GetString(ReadExact(s, len))}");
    }

    static string Query(string request)
    {
        using var c = Connect() ?? throw new IOException("adb server not running");
        var s = c.GetStream();
        Send(s, request);
        ExpectOkay(s);
        var len = Convert.ToInt32(Encoding.ASCII.GetString(ReadExact(s, 4)), 16);
        return Encoding.UTF8.GetString(ReadExact(s, len));
    }

    static string Shell(string serial, string command)
    {
        using var c = Connect() ?? throw new IOException("adb server not running");
        var s = c.GetStream();
        Send(s, $"host:transport:{serial}");
        ExpectOkay(s);
        Send(s, $"shell:{command}");
        ExpectOkay(s);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
