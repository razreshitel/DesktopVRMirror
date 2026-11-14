using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;

namespace DesktopVRMirror.Media;

// mutes hidden windows' processes
sealed class HiddenAudioMuter : IDisposable
{
    const int PollMs = 1000;
    sealed record Muted(string Device, string Session, uint Pid);

    readonly object _lock = new();
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _thread;
    volatile bool _stop;
    HashSet<uint> _want = new();
    // instance id -> muted session
    readonly Dictionary<string, Muted> _muted = new();
    static string StateFile => Path.Combine(Config.Paths.LocalDir, "muted-sessions.json");

    public HiddenAudioMuter()
    {
        _thread = new Thread(Run) { Name = "AudioMute", IsBackground = true };
        _thread.Start();
    }

    // window pids to silence
    public void Want(HashSet<uint> pids)
    {
        lock (_lock)
        {
            if (pids.SetEquals(_want)) return;
            _want = pids;
        }
        _wake.Set();
    }

    void Run()
    {
        try { RestoreAfterCrash(); }
        catch (Exception ex) { Log.Error("Audio mute restore", ex); }
        while (!_stop)
        {
            HashSet<uint> want;
            lock (_lock) want = _want;
            if (want.Count > 0 || _muted.Count > 0)
            {
                try { Apply(want); }
                catch (Exception ex) { Log.Error("Audio mute", ex); }
            }
            _wake.WaitOne(PollMs);
        }
        try { Apply(new HashSet<uint>()); }
        catch (Exception ex) { Log.Error("Audio unmute on exit", ex); }
    }

    void Apply(HashSet<uint> want)
    {
        var procs = want.Count > 0 ? Snapshot() : new Dictionary<uint, (uint Parent, string Exe)>();
        var seen = new HashSet<string>();
        var changed = false;
        using var en = new MMDeviceEnumerator();
        foreach (var dev in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using var _ = dev;
            var mgr = dev.AudioSessionManager;
            mgr.RefreshSessions();
            var list = mgr.Sessions;
            for (var i = 0; i < list.Count; i++)
            {
                using var s = list[i];
                if (s.IsSystemSoundsSession) continue;
                var pid = s.GetProcessID;
                var inst = dev.ID + "|" + s.GetSessionInstanceIdentifier;
                seen.Add(inst);
                var vol = s.SimpleAudioVolume;
                var target = want.Count > 0 && Owner(pid, want, procs);
                if (target && !_muted.ContainsKey(inst))
                {
                    // user's own mute stays theirs
                    if (vol.Mute) continue;
                    vol.Mute = true;
                    _muted[inst] = new Muted(dev.ID, s.GetSessionIdentifier, pid);
                    changed = true;
                    Log.Info($"Muted hidden window audio pid {pid}");
                }
                else if (!target && _muted.Remove(inst))
                {
                    vol.Mute = false;
                    changed = true;
                    Log.Info($"Unmuted window audio pid {pid}");
                }
            }
        }
        // ended sessions
        foreach (var k in _muted.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _muted.Remove(k);
            changed = true;
        }
        if (changed) Save();
    }

    // pid or same-exe child of it
    static bool Owner(uint pid, HashSet<uint> want, Dictionary<uint, (uint Parent, string Exe)> procs)
    {
        if (want.Contains(pid)) return true;
        if (!procs.TryGetValue(pid, out var me)) return false;
        var cur = me.Parent;
        for (var depth = 0; depth < 8 && cur != 0; depth++)
        {
            if (!procs.TryGetValue(cur, out var p) || !string.Equals(p.Exe, me.Exe, StringComparison.OrdinalIgnoreCase)) return false;
            if (want.Contains(cur)) return true;
            cur = p.Parent;
        }
        return false;
    }

    void Save()
    {
        try
        {
            if (_muted.Count == 0) File.Delete(StateFile);
            else File.WriteAllText(StateFile, JsonSerializer.Serialize(_muted.Values.Select(m => new[] { m.Device, m.Session }).Distinct().ToList()));
        }
        catch (Exception ex) { Log.Warn($"Audio mute state: {ex.Message}"); }
    }

    // left muted by a crash
    static void RestoreAfterCrash()
    {
        if (!File.Exists(StateFile)) return;
        var saved = JsonSerializer.Deserialize<List<string[]>>(File.ReadAllText(StateFile)) ?? new();
        var keys = saved.Where(a => a.Length == 2).Select(a => a[0] + "|" + a[1]).ToHashSet();
        using var en = new MMDeviceEnumerator();
        foreach (var dev in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using var _ = dev;
            var mgr = dev.AudioSessionManager;
            mgr.RefreshSessions();
            var list = mgr.Sessions;
            for (var i = 0; i < list.Count; i++)
            {
                using var s = list[i];
                if (!keys.Contains(dev.ID + "|" + s.GetSessionIdentifier) || !s.SimpleAudioVolume.Mute) continue;
                s.SimpleAudioVolume.Mute = false;
                Log.Info($"Unmuted session left muted by last run, pid {s.GetProcessID}");
            }
        }
        File.Delete(StateFile);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static Dictionary<uint, (uint Parent, string Exe)> Snapshot()
    {
        var map = new Dictionary<uint, (uint, string)>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (var ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                map[e.th32ProcessID] = (e.th32ParentProcessID, e.szExeFile);
        }
        finally { CloseHandle(snap); }
        return map;
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(3000);
    }
}
