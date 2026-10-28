using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

// bounce focus off admin windows
sealed class AdminFocus
{
    const int SW_MINIMIZE = 6;

    IntPtr _last, _good;

    // restored window title
    public event Action<string>? Bounced;
    public Func<long>? PhysicalTicks;

    public void Tick()
    {
        var fg = GetForegroundWindow();
        if (fg == _last) return;
        _last = fg;
        if (fg == IntPtr.Zero) return;
        if (!ElevatedBridge.WindowElevated(fg))
        {
            _good = fg;
            return;
        }
        if (ElevatedBridge.Connected || ElevatedBridge.Pending || IsUac(fg)) return;
        // only switches made from VR
        var inject = InputInjector.LastInjectTicks;
        if (Environment.TickCount64 - inject > 1500 || inject < (PhysicalTicks?.Invoke() ?? 0)) return;
        var name = ProcessName(fg);
        var target = _good != IntPtr.Zero && IsWindow(_good) && IsWindowVisible(_good) ? _good : IntPtr.Zero;
        var how = Restore(fg, target);
        Log.Info($"Admin window {name} focused, {how}");
        Bounced?.Invoke(target != IntPtr.Zero ? Capture.WindowSource.TitleOf(target) : "");
        _last = GetForegroundWindow();
    }

    static string Restore(IntPtr admin, IntPtr target)
    {
        if (target != IntPtr.Zero)
        {
            if (SetForegroundWindow(target) && GetForegroundWindow() == target) return "returned";
            SwitchToThisWindow(target, true);
            if (GetForegroundWindow() == target) return "returned by switch";
        }
        ShowWindowAsync(admin, SW_MINIMIZE);
        return target == IntPtr.Zero ? "minimized, no window to return to" : "minimized";
    }

    static bool IsUac(IntPtr hwnd) => ProcessName(hwnd).Equals("consent", StringComparison.OrdinalIgnoreCase);

    static string ProcessName(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return "?"; }
    }
}
