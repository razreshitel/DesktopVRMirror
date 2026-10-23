using System.Runtime.InteropServices;
using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

enum MouseButton { Left, Right, Middle }

// mouse into Windows: SendInput or PostMessage
static class InputInjector
{
    static readonly int InputSize = Marshal.SizeOf<INPUT>();

    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);

    static readonly HashSet<string> RdpClasses = new() { "IHWindowClass", "OPWindowClass", "UIMainClass", "TscShellContainerClass" };

    // Hyper-V, mstsc: absolute raw input is misplaced
    static bool IsRdpAt(int x, int y)
    {
        var h = WindowFromPoint(new POINT { X = x, Y = y });
        var sb = new System.Text.StringBuilder(64);
        for (int i = 0; i < 8 && h != IntPtr.Zero; i++, h = GetParent(h))
        {
            sb.Clear();
            GetClassName(h, sb, sb.Capacity);
            if (RdpClasses.Contains(sb.ToString())) return true;
        }
        return false;
    }

    // admin window, no helper: input is blocked
    public static event Action? ElevatedBlocked;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder sb, int max);

    static readonly HashSet<string> NotchClasses = new() { "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow" };

    // apps that drop partial wheel deltas
    public static bool NotchOnly(IntPtr hwnd) => IsConsole(hwnd);

    // conhost or Windows Terminal
    public static bool IsConsole(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var root = GetAncestor(hwnd, 2);
        var sb = new System.Text.StringBuilder(64);
        GetClassName(root != IntPtr.Zero ? root : hwnd, sb, sb.Capacity);
        return NotchClasses.Contains(sb.ToString());
    }

    public static bool NotchOnlyAt(int x, int y) => NotchOnly(WindowFromPoint(new POINT { X = x, Y = y }));

    // last time we injected, for "click from VR"
    public static long LastInjectTicks { get; private set; }

    public static void MoveTo(int x, int y, bool local = false)
    {
        if (!local && ElevatedBridge.Connected && ElevatedBridge.PointElevated(x, y) && ElevatedBridge.TrySend($"M {x} {y}"))
        {
            LastInjectTicks = Environment.TickCount64;
            return;
        }
        if (IsRdpAt(x, y))
        {
            // exact position, then a real-looking nudge
            Place(x, y);
            SendRelative(MOUSEEVENTF_MOVE, 0);
            return;
        }
        SendMouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, x, y, 0);
    }

    public static void Button(MouseButton b, bool down, int x, int y, bool local = false)
    {
        if (!local && ElevatedBridge.PointElevated(x, y))
        {
            if (ElevatedBridge.Connected && ElevatedBridge.TrySend($"B {(int)b} {(down ? 1 : 0)} {x} {y}"))
            {
                LastInjectTicks = Environment.TickCount64;
                return;
            }
            // half-delivered clicks trap the mouse
            if (down) ElevatedBlocked?.Invoke();
            return;
        }
        uint f = b switch
        {
            MouseButton.Left => down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP,
            MouseButton.Right => down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP,
            _ => down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP,
        };
        if (IsRdpAt(x, y))
        {
            Place(x, y);
            SendRelative(f, 0);
            return;
        }
        SendMouse(f | MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, x, y, 0);
    }

    public static void Wheel(int delta, bool horizontal, bool local = false)
    {
        if (!local && ElevatedBridge.Connected && GetCursorPos(out var c) && ElevatedBridge.PointElevated(c.X, c.Y)
            && ElevatedBridge.TrySend($"W {delta} {(horizontal ? 1 : 0)}")) return;
        SendMouse(horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL, 0, 0, (uint)delta);
    }

    // marked ours before the hook sees it
    static void Place(int x, int y)
    {
        LastInjectTicks = Environment.TickCount64;
        SetCursorPos(x, y);
    }

    static void SendRelative(uint flags, uint data)
    {
        var mi = new MOUSEINPUT { mouseData = data, dwFlags = flags, dwExtraInfo = VrTag };
        var input = new[] { new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = mi } } };
        if (SendInput(1, input, InputSize) == 0) Log.Warn($"SendInput failed: {Marshal.GetLastWin32Error()}");
        LastInjectTicks = Environment.TickCount64;
    }

    static void SendMouse(uint flags, int x, int y, uint data)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        var mi = new MOUSEINPUT
        {
            dx = (int)Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1)),
            dy = (int)Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1)),
            mouseData = data,
            dwFlags = flags,
            dwExtraInfo = VrTag,
        };
        var input = new[] { new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = mi } } };
        if (SendInput(1, input, InputSize) == 0) Log.Warn($"SendInput failed: {Marshal.GetLastWin32Error()}");
        LastInjectTicks = Environment.TickCount64;
    }

    // window messages, no real cursor
    public static void PostMouse(IntPtr top, int sx, int sy, uint msg, int wheel = 0, uint keys = 0)
    {
        var target = DeepestChild(top, sx, sy);
        IntPtr l;
        if (msg is WM_MOUSEWHEEL or WM_MOUSEHWHEEL)
        {
            l = MakeLParam(sx, sy);
            PostMessage(target, msg, (IntPtr)((wheel << 16) | (int)keys), l);
        }
        else
        {
            var p = new POINT { X = sx, Y = sy };
            ScreenToClient(target, ref p);
            PostMessage(target, msg, (IntPtr)keys, MakeLParam(p.X, p.Y));
        }
        LastInjectTicks = Environment.TickCount64;
    }

    static IntPtr DeepestChild(IntPtr hwnd, int sx, int sy)
    {
        for (int i = 0; i < 16; i++)
        {
            var p = new POINT { X = sx, Y = sy };
            ScreenToClient(hwnd, ref p);
            var child = ChildWindowFromPointEx(hwnd, p, CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT);
            if (child == IntPtr.Zero || child == hwnd) return hwnd;
            hwnd = child;
        }
        return hwnd;
    }
}
