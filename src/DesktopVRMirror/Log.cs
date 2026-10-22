using DesktopVRMirror.Config;

namespace DesktopVRMirror;

static class Log
{
    static readonly object _lock = new();
    static StreamWriter? _w;
    public static string FilePath { get; private set; } = "";

    public static void Init(string name = "desktopvrmirror")
    {
        FilePath = Path.Combine(Paths.LogDir, name + ".log");
        var prev = Path.Combine(Paths.LogDir, name + ".prev.log");
        try
        {
            if (File.Exists(FilePath)) File.Copy(FilePath, prev, true);
        }
        catch { }
        _w = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
    }

    public static void Info(string msg) => Write("INF", msg);
    public static void Warn(string msg) => Write("WRN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERR", ex == null ? msg : $"{msg}: {ex}");

    static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {level} [{Environment.CurrentManagedThreadId}] {msg}";
        lock (_lock)
        {
            _w?.WriteLine(line);
            System.Diagnostics.Debug.WriteLine(line);
        }
    }
}
