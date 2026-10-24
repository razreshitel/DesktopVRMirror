using System.Runtime.InteropServices;

namespace DesktopVRMirror.Input;

// mic level to avatar JawOpen
sealed class MicMouth : IDisposable
{
    const int Rate = 16000, BufMs = 20, Buffers = 4;
    const uint CallbackEvent = 0x50000, WhdrDone = 1;
    static readonly string[] Params = { "/avatar/parameters/v2/JawOpen", "/avatar/parameters/JawOpen" };

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSec;
        public ushort Align, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr
    {
        public IntPtr Data;
        public uint Length, Recorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref WaveFormat fmt, IntPtr callback, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

    static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();
    static readonly int FlagsAt = (int)Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.Flags));
    static readonly int RecordedAt = (int)Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.Recorded));

    readonly VrcOsc _osc = new();
    Thread? _thread;
    volatile bool _stop;
    float _gateDb = -45f;

    public bool Running => _thread != null;
    public float PeakDb { get; private set; } = -100;
    public string? Error { get; private set; }

    public void Apply(bool on, float gateDb)
    {
        _gateDb = gateDb;
        if (on && _thread == null)
        {
            _stop = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "MicMouth" };
            _thread.Start();
        }
        else if (!on && _thread != null) Stop();
    }

    void Stop()
    {
        _stop = true;
        _thread?.Join(1000);
        _thread = null;
    }

    // 0..1 from dB above the gate
    public static float Open(float db, float gateDb) => Math.Clamp((db - gateDb) / 24f, 0f, 1f);

    void Run()
    {
        var fmt = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, Bits = 16, Align = 2, BytesPerSec = Rate * 2 };
        using var ev = new AutoResetEvent(false);
        var bytes = Rate * BufMs / 1000 * 2;
        var hdrs = new IntPtr[Buffers];
        var r = waveInOpen(out var h, -1, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
        if (r != 0)
        {
            Error = $"микрофон недоступен (код {r})";
            Log.Warn($"MicMouth: waveInOpen {r}");
            _thread = null;
            return;
        }
        Error = null;
        Log.Info("MicMouth started");
        try
        {
            for (int i = 0; i < Buffers; i++)
            {
                hdrs[i] = Marshal.AllocHGlobal(HdrSize);
                var hdr = new WaveHdr { Data = Marshal.AllocHGlobal(bytes), Length = (uint)bytes };
                Marshal.StructureToPtr(hdr, hdrs[i], false);
                waveInPrepareHeader(h, hdrs[i], HdrSize);
                waveInAddBuffer(h, hdrs[i], HdrSize);
            }
            waveInStart(h);
            float level = 0, sent = -1;
            long sentAt = 0;
            var samples = new short[bytes / 2];
            while (!_stop)
            {
                ev.WaitOne(200);
                foreach (var p in hdrs)
                {
                    if (((uint)Marshal.ReadInt32(p, FlagsAt) & WhdrDone) == 0) continue;
                    var n = Marshal.ReadInt32(p, RecordedAt) / 2;
                    Marshal.Copy(Marshal.ReadIntPtr(p), samples, 0, n);
                    Marshal.WriteInt32(p, FlagsAt, Marshal.ReadInt32(p, FlagsAt) & ~(int)WhdrDone);
                    if (!_stop) waveInAddBuffer(h, p, HdrSize);
                    if (n == 0) continue;

                    double sum = 0;
                    for (int i = 0; i < n; i++) sum += samples[i] * (double)samples[i];
                    var db = 10 * Math.Log10(sum / n / (32768.0 * 32768.0) + 1e-10);
                    PeakDb = Math.Max(PeakDb, (float)db);
                    var target = Open((float)db, _gateDb);
                    // fast open, slow close
                    level += (target - level) * (target > level ? 0.6f : 0.25f);
                    if (level < 0.01f) level = 0;

                    var now = Environment.TickCount64;
                    if (Math.Abs(level - sent) > 0.02f || (level != sent && level == 0) || now - sentAt > 1000)
                    {
                        foreach (var a in Params) _osc.Float(a, level);
                        sent = level;
                        sentAt = now;
                    }
                }
            }
            foreach (var a in Params) _osc.Float(a, 0);
        }
        catch (Exception ex) { Log.Error("MicMouth", ex); }
        finally
        {
            waveInReset(h);
            foreach (var p in hdrs)
            {
                if (p == IntPtr.Zero) continue;
                waveInUnprepareHeader(h, p, HdrSize);
                Marshal.FreeHGlobal(Marshal.ReadIntPtr(p));
                Marshal.FreeHGlobal(p);
            }
            waveInClose(h);
            Log.Info("MicMouth stopped");
        }
    }

    public void Dispose()
    {
        Stop();
        _osc.Dispose();
    }
}
