using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Capture;

static class WindowSource
{
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const uint GW_OWNER = 4;
    const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int L, T, R, B; }

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    public sealed record Window(IntPtr Handle, WindowInfo Info, string ClassName);

    static readonly Dictionary<uint, string> ProcessNames = new();
    static readonly uint OwnPid = (uint)Environment.ProcessId;

    public static string IdOf(IntPtr hwnd) => "0x" + hwnd.ToString("X");

    public static IntPtr HandleOf(string id) =>
        id.StartsWith("0x") && long.TryParse(id.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out var v) ? (IntPtr)v : IntPtr.Zero;

    public static bool Exists(IntPtr hwnd) => IsWindow(hwnd);

    public static string TitleOf(IntPtr hwnd)
    {
        var len = GetWindowTextLength(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return Clean(sb.ToString());
    }

    public static void ProcessIdOf(IntPtr hwnd, out uint pid) => GetWindowThreadProcessId(hwnd, out pid);

    // log label
    public static string Describe(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        string name;
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
        catch { name = pid.ToString(); }
        return $"{name} {cls} '{TitleOf(hwnd)}'";
    }

    public static List<Window> Enumerate()
    {
        var list = new List<Window>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            var ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0 || (ex & WS_EX_NOACTIVATE) != 0) return true;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out var cloaked, 4) == 0 && cloaked != 0) return true;
            var len = GetWindowTextLength(h);
            if (len == 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == OwnPid) return true;

            var title = new StringBuilder(len + 1);
            GetWindowText(h, title, title.Capacity);
            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            GetClientRect(h, out var r);
            list.Add(new Window(h, new WindowInfo(IdOf(h), Clean(title.ToString()), ProcessName(pid), r.R - r.L, r.B - r.T, IsIconic(h)), cls.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // drop invisible format marks
    public static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            var cat = char.GetUnicodeCategory(ch);
            if (cat is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Control) continue;
            sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    static string ProcessName(uint pid)
    {
        if (ProcessNames.TryGetValue(pid, out var n)) return n;
        try { n = Process.GetProcessById((int)pid).ProcessName; }
        catch { n = "?"; }
        if (ProcessNames.Count > 512) ProcessNames.Clear();
        ProcessNames[pid] = n;
        return n;
    }
}
