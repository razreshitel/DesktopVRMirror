using System.Runtime.InteropServices;

namespace DesktopVRMirror.Input;

// physical mouse activity, injected input ignored
sealed class MouseWatcher : IDisposable
{
    const int WH_MOUSE_LL = 14;
    const uint LLMHF_INJECTED = 0x01, WM_QUIT = 0x0012;

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public Native.POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    readonly HookProc _proc;
    readonly Thread _thread;
    uint _threadId;
    long _last;

    public long LastPhysicalTicks => Interlocked.Read(ref _last);

    public MouseWatcher()
    {
        _proc = Hook;
        _thread = new Thread(Run) { IsBackground = true, Name = "MouseHook" };
        _thread.Start();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        var hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
        {
            Log.Warn("Mouse hook failed");
            return;
        }
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
            // SetCursorPos looks physical
            if ((info.flags & LLMHF_INJECTED) == 0 && Environment.TickCount64 - InputInjector.LastInjectTicks > 60)
                Interlocked.Exchange(ref _last, Environment.TickCount64);
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }
}
