using System.Text;
using DesktopVRMirror.Contracts;
using Google.FlatBuffers;

namespace DesktopVRMirror.Slime;

// SteamVR roles shared by SlimeVR
public sealed record SlimeSteamVr(
    bool Waist, bool Chest,
    bool LeftFoot, bool RightFoot,
    bool LeftKnee, bool RightKnee,
    bool LeftElbow, bool RightElbow,
    bool LeftHand, bool RightHand,
    bool Auto)
{
    public int Count => new[] { Waist, Chest, LeftFoot, RightFoot, LeftKnee, RightKnee, LeftElbow, RightElbow, LeftHand, RightHand }.Count(b => b);

    public static readonly SlimeSteamVr None = new(false, false, false, false, false, false, false, false, false, false, false);
}

// VRChat OSC output
public sealed record SlimeOsc(bool Enabled, int PortIn, int PortOut, string Address, bool OscQuery);

public sealed record SlimeOutputs(SlimeSteamVr? SteamVr, SlimeOsc? Osc);

// SolarXR flatbuffers, schema github.com/SlimeVR/SolarXR-Protocol
static class SolarXr
{
    // DataFeedMessage union
    const byte StartDataFeed = 2, DataFeedUpdate = 3;

    // RpcMessage union
    const byte ResetRequest = 3, ResetResponse = 4, SettingsRequest = 6, SettingsResponse = 7, ChangeSettingsRequest = 8;
    const byte SetPauseTracking = 40, PauseStateRequest = 52, PauseStateResponse = 53;

    // tracker status
    const byte StatusOk = 2, StatusBusy = 3, StatusOccluded = 5;

    public static byte[] StartFeed(ushort everyMs)
    {
        var b = new FlatBufferBuilder(256);
        b.StartTable(13);
        b.AddBool(0, true, false);
        b.AddBool(1, true, false);
        var trackerMask = b.EndTable();
        b.StartTable(2);
        b.AddOffset(0, trackerMask, 0);
        b.AddBool(1, true, false);
        var deviceMask = b.EndTable();
        b.StartTable(6);
        b.AddUshort(0, everyMs, 0);
        b.AddOffset(1, deviceMask, 0);
        var config = b.EndTable();
        var feeds = OffsetVector(b, config);
        b.StartTable(1);
        b.AddOffset(0, feeds, 0);
        var start = b.EndTable();
        b.StartTable(2);
        b.AddByte(0, StartDataFeed, 0);
        b.AddOffset(1, start, 0);
        var header = b.EndTable();
        var msgs = OffsetVector(b, header);
        b.StartTable(3);
        b.AddOffset(0, msgs, 0);
        b.Finish(b.EndTable());
        return b.SizedByteArray();
    }

    public static byte[] RequestSettings()
    {
        var b = new FlatBufferBuilder(64);
        b.StartTable(0);
        return Rpc(b, SettingsRequest, b.EndTable(), null);
    }

    // delay null: server setting
    public static byte[] Reset(SlimeResetKind kind, uint tx, float? delay)
    {
        var b = new FlatBufferBuilder(64);
        b.StartTable(3);
        b.AddByte(0, (byte)kind, 255);
        if (delay is { } d) b.AddFloat(2, d, -1);
        return Rpc(b, ResetRequest, b.EndTable(), tx);
    }

    public static byte[] SetPause(bool paused)
    {
        var b = new FlatBufferBuilder(64);
        b.StartTable(1);
        b.AddBool(0, paused, false);
        return Rpc(b, SetPauseTracking, b.EndTable(), null);
    }

    public static byte[] RequestPause()
    {
        var b = new FlatBufferBuilder(64);
        b.StartTable(0);
        return Rpc(b, PauseStateRequest, b.EndTable(), null);
    }

    public static byte[] ChangeOutputs(SlimeSteamVr? steam, SlimeOsc? osc)
    {
        var b = new FlatBufferBuilder(256);
        var steamOff = 0;
        if (steam != null)
        {
            b.StartTable(15);
            b.AddBool(0, steam.Waist, false);
            b.AddBool(1, steam.Chest, false);
            b.AddBool(6, steam.Auto, false);
            b.AddBool(7, steam.LeftFoot, false);
            b.AddBool(8, steam.RightFoot, false);
            b.AddBool(9, steam.LeftKnee, false);
            b.AddBool(10, steam.RightKnee, false);
            b.AddBool(11, steam.LeftElbow, false);
            b.AddBool(12, steam.RightElbow, false);
            b.AddBool(13, steam.LeftHand, false);
            b.AddBool(14, steam.RightHand, false);
            steamOff = b.EndTable();
        }
        var oscOff = 0;
        if (osc != null)
        {
            // server copies every field
            var addr = b.CreateString(osc.Address).Value;
            b.StartTable(4);
            b.AddBool(0, osc.Enabled, false);
            b.AddUshort(1, (ushort)osc.PortIn, 0);
            b.AddUshort(2, (ushort)osc.PortOut, 0);
            b.AddOffset(3, addr, 0);
            var settings = b.EndTable();
            b.StartTable(3);
            b.AddOffset(0, settings, 0);
            b.AddBool(2, osc.OscQuery, false);
            oscOff = b.EndTable();
        }
        b.StartTable(15);
        if (steamOff != 0) b.AddOffset(0, steamOff, 0);
        if (oscOff != 0) b.AddOffset(4, oscOff, 0);
        return Rpc(b, ChangeSettingsRequest, b.EndTable(), null);
    }

    static int OffsetVector(FlatBufferBuilder b, int item)
    {
        b.StartVector(4, 1, 4);
        b.AddOffset(item);
        return b.EndVector().Value;
    }

    static byte[] Rpc(FlatBufferBuilder b, byte type, int message, uint? tx)
    {
        b.StartTable(3);
        if (tx is { } id)
        {
            // TransactionId struct inline
            b.Prep(4, 4);
            b.PutUint(id);
            b.AddStruct(0, b.Offset, 0);
        }
        b.AddByte(1, type, 0);
        b.AddOffset(2, message, 0);
        var header = b.EndTable();
        var msgs = OffsetVector(b, header);
        b.StartTable(3);
        b.AddOffset(1, msgs, 0);
        b.Finish(b.EndTable());
        return b.SizedByteArray();
    }

    // parsed incoming bundle
    public sealed class Inbound
    {
        public List<SlimeTracker>? Trackers;
        public SlimeSteamVr? SteamVr;
        public SlimeOsc? Osc;
        public bool HasSettings;
        // server version hint
        public int SettingsFields;
        public bool? Paused;
        public List<(SlimeResetKind Kind, bool Finished, int Progress, int Duration, uint? Tx)> Resets = new();
    }

    public static Inbound Parse(byte[] data)
    {
        var r = new Inbound();
        var root = Tbl.Root(data);
        for (var i = 0; i < root.VecLen(0); i++)
        {
            var h = root.VecTable(0, i);
            if (h.U8(0) != DataFeedUpdate || h.Table(1) is not { } update) continue;
            var found = new List<(int Part, SlimeTracker T)>();
            for (var d = 0; d < update.VecLen(0); d++)
            {
                // invalid entries for devices without trackers
                try
                {
                    if (Device(update.VecTable(0, d), out var part) is { } t) found.Add((part, t));
                }
                catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException) { }
            }
            // head to feet
            r.Trackers = found.OrderBy(x => x.Part).Select(x => x.T).ToList();
        }
        for (var i = 0; i < root.VecLen(1); i++)
        {
            var h = root.VecTable(1, i);
            var type = h.U8(1);
            if (h.Table(2) is not { } m) continue;
            if (type == PauseStateResponse) r.Paused = m.Bool(0);
            else if (type == SettingsResponse)
            {
                r.HasSettings = true;
                for (var f = 0; f < 32; f++)
                    if (m.Has(f)) r.SettingsFields = f + 1;
                if (m.Table(0) is { } s)
                    r.SteamVr = new SlimeSteamVr(s.Bool(0), s.Bool(1), s.Bool(7), s.Bool(8), s.Bool(9), s.Bool(10), s.Bool(11), s.Bool(12), s.Bool(13), s.Bool(14), s.Bool(6));
                if (m.Table(4) is { } v && v.Table(0) is { } o)
                    r.Osc = new SlimeOsc(o.Bool(0), o.U16(1), o.U16(2), o.Str(3) ?? "", v.Bool(2));
            }
            else if (type == ResetResponse)
            {
                uint? tx = h.Has(0) ? h.StructU32(0) : null;
                r.Resets.Add(((SlimeResetKind)m.U8(0), m.U8(1) == 1, m.I32(3), m.I32(4), tx));
            }
        }
        return r;
    }

    static SlimeTracker? Device(Tbl dev, out int order)
    {
        order = int.MaxValue;
        var names = new List<string>();
        string? detail = null;
        var imu = false;
        var online = false;
        for (var i = 0; i < dev.VecLen(4); i++)
        {
            var t = dev.VecTable(4, i);
            var status = t.U8(2);
            if (status is StatusOk or StatusBusy or StatusOccluded) online = true;
            if (t.Table(1) is not { } info) continue;
            if (info.Bool(11) || info.Bool(5) || !info.Bool(6)) continue;
            imu = true;
            var custom = info.Str(8);
            var display = info.Str(7);
            var part = BodyPartName(info.U8(1));
            if (part != null) order = Math.Min(order, info.U8(1));
            names.Add(part ?? (string.IsNullOrWhiteSpace(custom) ? display ?? "Трекер" : custom));
            detail ??= !string.IsNullOrWhiteSpace(custom) ? custom : display;
        }
        if (!imu) return null;
        var id = dev.Has(0) ? dev.StructU8(0) : -1;
        var hw = dev.Table(3);
        var battery = float.NaN;
        var voltage = float.NaN;
        TimeSpan? runtime = null;
        if (hw is { } s)
        {
            if (s.Has(6))
            {
                // 255 is -1, shown as 0
                var pct = s.U8(6);
                battery = pct > 100 ? 0f : pct / 100f;
            }
            if (s.Has(5)) voltage = s.F32(5);
            if (s.Has(11) && s.I64(11) > 0) runtime = TimeSpan.FromMicroseconds(s.I64(11));
        }
        var name = string.Join(", ", names);
        if (detail == name) detail = null;
        // same rule as SlimeVR GUI
        var charging = !float.IsNaN(voltage) && voltage > 4.3f;
        return new SlimeTracker(id, name, detail, battery, voltage, charging, online) { Runtime = runtime };
    }

    public static string? BodyPartName(int part) => part switch
    {
        1 => "Голова",
        2 => "Шея",
        3 => "Грудь",
        4 => "Талия",
        5 => "Таз",
        6 => "Левое бедро",
        7 => "Правое бедро",
        8 => "Левая голень",
        9 => "Правая голень",
        10 => "Левая стопа",
        11 => "Правая стопа",
        14 => "Левое предплечье",
        15 => "Правое предплечье",
        16 => "Левое плечо",
        17 => "Правое плечо",
        18 => "Левая кисть",
        19 => "Правая кисть",
        20 => "Левая ключица",
        21 => "Правая ключица",
        22 => "Верх груди",
        23 => "Таз слева",
        24 => "Таз справа",
        _ => null,
    };

    // bounds-checked table reader
    readonly struct Tbl
    {
        readonly byte[] _b;
        readonly int _p;

        Tbl(byte[] b, int p)
        {
            _b = b;
            _p = p;
        }

        public static Tbl Root(byte[] b) => new(b, Int(b, 0));

        static int Int(byte[] b, int at) => BitConverter.ToInt32(b, at);

        int Field(int slot)
        {
            var vt = _p - Int(_b, _p);
            var vlen = BitConverter.ToUInt16(_b, vt);
            var at = 4 + slot * 2;
            if (at + 2 > vlen) return 0;
            var off = BitConverter.ToUInt16(_b, vt + at);
            return off == 0 ? 0 : _p + off;
        }

        public bool Has(int slot) => Field(slot) != 0;
        public byte U8(int slot) => Field(slot) is var a and > 0 ? _b[a] : (byte)0;
        public bool Bool(int slot) => U8(slot) != 0;
        public int U16(int slot) => Field(slot) is var a and > 0 ? BitConverter.ToUInt16(_b, a) : 0;
        public int I32(int slot) => Field(slot) is var a and > 0 ? Int(_b, a) : 0;
        public long I64(int slot) => Field(slot) is var a and > 0 ? BitConverter.ToInt64(_b, a) : 0;
        public float F32(int slot) => Field(slot) is var a and > 0 ? BitConverter.ToSingle(_b, a) : 0;
        public byte StructU8(int slot) => U8(slot);
        public uint StructU32(int slot) => Field(slot) is var a and > 0 ? BitConverter.ToUInt32(_b, a) : 0;

        public Tbl? Table(int slot)
        {
            var a = Field(slot);
            return a == 0 ? null : new Tbl(_b, a + Int(_b, a));
        }

        public string? Str(int slot)
        {
            var a = Field(slot);
            if (a == 0) return null;
            var s = a + Int(_b, a);
            return Encoding.UTF8.GetString(_b, s + 4, Int(_b, s));
        }

        int Vec(int slot, out int len)
        {
            var a = Field(slot);
            len = 0;
            if (a == 0) return 0;
            var v = a + Int(_b, a);
            len = Int(_b, v);
            return v + 4;
        }

        public int VecLen(int slot)
        {
            Vec(slot, out var n);
            return n;
        }

        public Tbl VecTable(int slot, int i)
        {
            var e = Vec(slot, out _) + i * 4;
            return new Tbl(_b, e + Int(_b, e));
        }
    }
}
