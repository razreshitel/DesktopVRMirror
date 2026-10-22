using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

// remembers game window and cursor around VR clicks
sealed class FocusGuard
{
    POINT _cursor;
    IntPtr _foreground;
    bool _active;

    public void Begin()
    {
        if (_active) return;
        _active = true;
        GetCursorPos(out _cursor);
        _foreground = GetForegroundWindow();
    }

    // real mouse took over, keep its position
    public void Cancel() => _active = false;

    public void End(bool returnCursor, bool keepFocus)
    {
        if (!_active) return;
        _active = false;
        if (returnCursor) SetCursorPos(_cursor.X, _cursor.Y);
        if (keepFocus && _foreground != IntPtr.Zero && IsWindow(_foreground) && GetForegroundWindow() != _foreground)
        {
            if (!SetForegroundWindow(_foreground)) Log.Warn("FocusGuard: could not restore foreground window");
        }
    }

    public static void Focus(IntPtr hwnd)
    {
        if (GetForegroundWindow() != hwnd && !SetForegroundWindow(hwnd)) Log.Warn($"SetForegroundWindow failed for 0x{hwnd:X}");
    }
}
