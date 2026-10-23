using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopVRMirror.Input;

// input into admin windows through an elevated copy of the app
static class ElevatedBridge
{
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x0008;
    const int TokenElevation = 20;

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int cls, out int value, int len, out int ret);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);

    static NamedPipeClientStream? _pipe;
    static StreamWriter? _writer;
    static readonly object Lock = new();
    static readonly Dictionary<uint, (bool elevated, long at)> Cache = new();

    public static bool Connected => _writer != null && _pipe is { IsConnected: true };

    // UAC prompt open
    public static bool Pending { get; private set; }

    // UAC prompt once
    public static string Start()
    {
        if (Connected) return "ok";
        if (Pending) return "уже ждёт подтверждения UAC";
        Pending = true;
        // fresh name, an old helper may hold one
        var name = $"dvrm-elevated-{Environment.ProcessId}-{Environment.TickCount64}";
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--elevated-helper {name} {Environment.ProcessId}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None);
            pipe.Connect(15000);
            lock (Lock)
            {
                _pipe = pipe;
                _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            }
            Log.Info("Elevated helper connected");
            return "ok";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "отменено в UAC";
        }
        catch (Exception ex)
        {
            Log.Warn($"Elevated helper: {ex.Message}");
            return ex.Message;
        }
        finally { Pending = false; }
    }

    static bool IsElevated(uint pid)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(pid, out var c) && Environment.TickCount64 - c.at < 5000) return c.elevated;
        }
        var result = false;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            if (OpenProcessToken(h, TOKEN_QUERY, out var tok))
            {
                if (GetTokenInformation(tok, TokenElevation, out var v, 4, out _)) result = v != 0;
                CloseHandle(tok);
            }
            // token hidden from us: elevated
            else result = true;
            CloseHandle(h);
        }
        else result = true; // access denied: likely elevated
        lock (Cache) Cache[pid] = (result, Environment.TickCount64);
        return result;
    }

    public static bool WindowElevated(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != 0 && pid != (uint)Environment.ProcessId && IsElevated(pid);
    }

    public static bool PointElevated(int x, int y) => WindowElevated(WindowFromPoint(new Native.POINT { X = x, Y = y }));

    // false: not sent, caller injects locally
    public static bool TrySend(string line)
    {
        lock (Lock)
        {
            if (_writer == null) return false;
            try
            {
                _writer.WriteLine(line);
                return true;
            }
            catch
            {
                _writer = null;
                _pipe?.Dispose();
                _pipe = null;
                Log.Warn("Elevated helper disconnected");
                return false;
            }
        }
    }

    // helper process side
    public static int RunHelper(string pipeName, int parentPid)
    {
        // elevated owner differs, so grant the user explicitly
        var security = new System.IO.Pipes.PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            PipeAccessRights.ReadWrite, System.Security.AccessControl.AccessControlType.Allow));
        using var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        if (!server.WaitForConnectionAsync().Wait(30000)) return 1;
        // only the parent app
        if (!GetNamedPipeClientProcessId(server.SafePipeHandle.DangerousGetHandle(), out var client) || client != parentPid)
        {
            Log.Warn($"Elevated helper: unexpected client {client}");
            return 1;
        }
        using var reader = new StreamReader(server, Encoding.UTF8);
        var parent = Process.GetProcessById(parentPid);
        while (!parent.HasExited && reader.ReadLine() is { } line)
        {
            var p = line.Split(' ', 4);
            try
            {
                switch (p[0])
                {
                    case "M": InputInjector.MoveTo(int.Parse(p[1]), int.Parse(p[2]), local: true); break;
                    case "B": InputInjector.Button((MouseButton)int.Parse(p[1]), p[2] == "1", int.Parse(p[3].Split(' ')[0]), int.Parse(p[3].Split(' ')[1]), local: true); break;
                    case "W": InputInjector.Wheel(int.Parse(p[1]), p[2] == "1", local: true); break;
                    case "K": TextSender.Key(p[1], p[2] == "1", local: true); break;
                    case "T": TextSender.Text(Encoding.UTF8.GetString(Convert.FromBase64String(p[1])), local: true); break;
                }
            }
            catch { }
        }
        return 0;
    }
}
