using System.Net.Sockets;
using System.Text;

namespace DesktopVRMirror.Input;

// VRChat OSC input, UDP 127.0.0.1:9000
sealed class VrcOsc : IDisposable
{
    const int Port = 9000;
    readonly UdpClient _udp = new();

    public string? LastError { get; private set; }

    // send now, optional sound
    public void Chatbox(string text, bool sound) => Send("/chatbox/input", text, true, sound);

    public void Typing(bool on) => Send("/chatbox/typing", null, on, null);

    internal static byte[] Encode(string address, string? text, bool flag, bool? flag2)
    {
        var buf = new List<byte>(256);
        Str(buf, address);
        var tags = "," + (text != null ? "s" : "") + (flag ? "T" : "F") + (flag2 is { } f2 ? (f2 ? "T" : "F") : "");
        Str(buf, tags);
        if (text != null) Str(buf, text);
        return buf.ToArray();
    }

    // avatar float parameter
    public void Float(string address, float value) => Send(EncodeFloat(address, value));

    internal static byte[] EncodeFloat(string address, float value)
    {
        var buf = new List<byte>(64);
        Str(buf, address);
        Str(buf, ",f");
        var b = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian) Array.Reverse(b);
        buf.AddRange(b);
        return buf.ToArray();
    }

    void Send(string address, string? text, bool flag, bool? flag2) => Send(Encode(address, text, flag, flag2));

    void Send(byte[] buf)
    {
        try
        {
            _udp.Send(buf, buf.Length, "127.0.0.1", Port);
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Warn($"OSC send: {ex.Message}");
        }
    }

    // null terminated, 4-byte aligned
    static void Str(List<byte> buf, string s)
    {
        buf.AddRange(Encoding.UTF8.GetBytes(s));
        buf.Add(0);
        while (buf.Count % 4 != 0) buf.Add(0);
    }

    public void Dispose() => _udp.Dispose();
}
