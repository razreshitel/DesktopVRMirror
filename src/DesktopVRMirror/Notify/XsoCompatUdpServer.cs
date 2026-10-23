using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Notify;

// XSOverlay-style notifications: JSON over UDP 127.0.0.1:42069
sealed class XsoCompatUdpServer : IDisposable
{
    public const int Port = 42069;

    readonly UdpClient? _udp;
    readonly CancellationTokenSource _cts = new();

    public event Action<Toast>? Received;
    public bool Listening => _udp != null;
    public string? Error { get; }

    public XsoCompatUdpServer()
    {
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
            _ = Task.Run(Loop);
            Log.Info($"Notification server on UDP {Port}");
        }
        catch (SocketException ex)
        {
            // XSOverlay itself may hold the port
            Error = ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? "порт занят другой программой" : ex.Message;
            Log.Warn($"Notification server UDP {Port}: {Error}");
        }
    }

    async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var r = await _udp!.ReceiveAsync(_cts.Token);
                if (!IPAddress.IsLoopback(r.RemoteEndPoint.Address)) continue;
                if (Parse(r.Buffer) is { } t) Received?.Invoke(t);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.Warn($"Notification receive: {ex.Message}"); }
        }
    }

    // tolerant: unknown fields ignored
    internal static Toast? Parse(byte[] data)
    {
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
        var root = doc.RootElement;
        string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        double Num(string name, double def) => root.TryGetProperty(name, out var v) && v.TryGetDouble(out var d) ? d : def;

        if (root.TryGetProperty("messageType", out var mt) && mt.TryGetInt32(out var type) && type != 1) return null;
        var title = Str("title");
        var content = Str("content");
        if (title.Length == 0 && content.Length == 0) return null;
        var timeout = Math.Clamp(Num("timeout", 3), 1, 30);
        var icon = Str("icon");
        var level = icon switch
        {
            "error" => ToastLevel.Bad,
            "warning" => ToastLevel.Warn,
            _ => ToastLevel.Info,
        };
        var source = Str("sourceApp");
        var b64 = root.TryGetProperty("useBase64Icon", out var ub) && ub.ValueKind == JsonValueKind.True;
        return new Toast(0, title.Length > 0 ? title : source, content, level, DateTime.Now.AddSeconds(timeout + 1.5))
        {
            Icon = level == ToastLevel.Info ? "info" : null,
            Source = source.Length > 0 ? source : "udp",
            Image = Picture(icon, b64),
        };
    }

    // base64 or local file path
    static ImageData? Picture(string icon, bool base64)
    {
        if (icon is "" or "default" or "error" or "warning") return null;
        try
        {
            if (base64)
            {
                var comma = icon.IndexOf(',');
                if (icon.StartsWith("data:") && comma > 0) icon = icon[(comma + 1)..];
                return Media.ImageDecode.Decode(Convert.FromBase64String(icon), 128);
            }
            if (Path.IsPathRooted(icon) && File.Exists(icon) && new FileInfo(icon).Length < 8 << 20)
                return Media.ImageDecode.Decode(File.ReadAllBytes(icon), 128);
        }
        catch (Exception ex) { Log.Warn($"Notification icon: {ex.Message}"); }
        return null;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _udp?.Dispose();
    }
}
