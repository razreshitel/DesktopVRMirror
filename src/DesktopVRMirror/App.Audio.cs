using System.Runtime.InteropServices;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror;

sealed partial class App
{
    readonly Media.HiddenAudioMuter _muter = new();
    long _muteCheckAt;

    delegate bool EnumProc(IntPtr hwnd, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);

    // hidden window overlays go silent
    void UpdateHiddenAudio()
    {
        var now = Environment.TickCount64;
        if (now < _muteCheckAt) return;
        _muteCheckAt = now + 250;
        var hidden = new HashSet<uint>();
        var shown = new HashSet<uint>();
        if (_vr.Running && _overlays != null)
        {
            var all = _settings.Value.AllHidden;
            foreach (var o in _overlays.Overlays)
            {
                if (o.Source != SourceKind.Window || o.SourceHandle == IntPtr.Zero) continue;
                AddPids(o.SourceHandle, all || o.S.Hidden ? hidden : shown);
            }
        }
        hidden.ExceptWith(shown);
        _muter.Want(hidden);
    }

    // UWP audio sits in child window process
    static void AddPids(IntPtr hwnd, HashSet<uint> to)
    {
        WindowSource.ProcessIdOf(hwnd, out var pid);
        if (pid != 0) to.Add(pid);
        EnumChildWindows(hwnd, (h, _) =>
        {
            WindowSource.ProcessIdOf(h, out var p);
            if (p != 0) to.Add(p);
            return true;
        }, IntPtr.Zero);
    }
}
