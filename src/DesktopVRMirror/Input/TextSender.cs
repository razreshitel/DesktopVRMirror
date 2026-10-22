using System.Runtime.InteropServices;
using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

// keyboard into Windows: Unicode or scancodes
static class TextSender
{
    const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_UNICODE = 0x0004, KEYEVENTF_SCANCODE = 0x0008;
    const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
    const uint KLF_ACTIVATE = 0x0001;
    static readonly int InputSize = Marshal.SizeOf<INPUT>();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadKeyboardLayout(string klid, uint flags);

    // set 1 scancodes, 0xE0xx = extended
    static readonly Dictionary<string, ushort> Codes = new()
    {
        ["Escape"] = 0x01, ["Digit1"] = 0x02, ["Digit2"] = 0x03, ["Digit3"] = 0x04, ["Digit4"] = 0x05, ["Digit5"] = 0x06,
        ["Digit6"] = 0x07, ["Digit7"] = 0x08, ["Digit8"] = 0x09, ["Digit9"] = 0x0A, ["Digit0"] = 0x0B, ["Minus"] = 0x0C,
        ["Equal"] = 0x0D, ["Backspace"] = 0x0E, ["Tab"] = 0x0F, ["KeyQ"] = 0x10, ["KeyW"] = 0x11, ["KeyE"] = 0x12,
        ["KeyR"] = 0x13, ["KeyT"] = 0x14, ["KeyY"] = 0x15, ["KeyU"] = 0x16, ["KeyI"] = 0x17, ["KeyO"] = 0x18,
        ["KeyP"] = 0x19, ["BracketLeft"] = 0x1A, ["BracketRight"] = 0x1B, ["Enter"] = 0x1C, ["ControlLeft"] = 0x1D,
        ["KeyA"] = 0x1E, ["KeyS"] = 0x1F, ["KeyD"] = 0x20, ["KeyF"] = 0x21, ["KeyG"] = 0x22, ["KeyH"] = 0x23,
        ["KeyJ"] = 0x24, ["KeyK"] = 0x25, ["KeyL"] = 0x26, ["Semicolon"] = 0x27, ["Quote"] = 0x28, ["Backquote"] = 0x29,
        ["ShiftLeft"] = 0x2A, ["Backslash"] = 0x2B, ["KeyZ"] = 0x2C, ["KeyX"] = 0x2D, ["KeyC"] = 0x2E, ["KeyV"] = 0x2F,
        ["KeyB"] = 0x30, ["KeyN"] = 0x31, ["KeyM"] = 0x32, ["Comma"] = 0x33, ["Period"] = 0x34, ["Slash"] = 0x35,
        ["ShiftRight"] = 0x36, ["NumpadMultiply"] = 0x37, ["AltLeft"] = 0x38, ["Space"] = 0x39, ["CapsLock"] = 0x3A,
        ["F1"] = 0x3B, ["F2"] = 0x3C, ["F3"] = 0x3D, ["F4"] = 0x3E, ["F5"] = 0x3F, ["F6"] = 0x40, ["F7"] = 0x41,
        ["F8"] = 0x42, ["F9"] = 0x43, ["F10"] = 0x44, ["NumLock"] = 0x45, ["ScrollLock"] = 0x46, ["Numpad7"] = 0x47,
        ["Numpad8"] = 0x48, ["Numpad9"] = 0x49, ["NumpadSubtract"] = 0x4A, ["Numpad4"] = 0x4B, ["Numpad5"] = 0x4C,
        ["Numpad6"] = 0x4D, ["NumpadAdd"] = 0x4E, ["Numpad1"] = 0x4F, ["Numpad2"] = 0x50, ["Numpad3"] = 0x51,
        ["Numpad0"] = 0x52, ["NumpadDecimal"] = 0x53, ["IntlBackslash"] = 0x56, ["F11"] = 0x57, ["F12"] = 0x58,
        ["NumpadEnter"] = 0xE01C, ["ControlRight"] = 0xE01D, ["NumpadDivide"] = 0xE035, ["PrintScreen"] = 0xE037,
        ["AltRight"] = 0xE038, ["Home"] = 0xE047, ["ArrowUp"] = 0xE048, ["PageUp"] = 0xE049, ["ArrowLeft"] = 0xE04B,
        ["ArrowRight"] = 0xE04D, ["End"] = 0xE04F, ["ArrowDown"] = 0xE050, ["PageDown"] = 0xE051, ["Insert"] = 0xE052,
        ["Delete"] = 0xE053, ["MetaLeft"] = 0xE05B, ["MetaRight"] = 0xE05C, ["ContextMenu"] = 0xE05D, ["Pause"] = 0x45,
    };

    // media keys have no scancode path
    static readonly Dictionary<string, ushort> VirtualOnly = new()
    {
        ["MediaPlayPause"] = 0xB3, ["MediaTrackNext"] = 0xB0, ["MediaTrackPrevious"] = 0xB1, ["MediaStop"] = 0xB2,
        ["AudioVolumeMute"] = 0xAD, ["AudioVolumeDown"] = 0xAE, ["AudioVolumeUp"] = 0xAF,
    };

    public static bool IsKnown(string code) => Codes.ContainsKey(code) || VirtualOnly.ContainsKey(code);

    public static void Key(string code, bool down, bool local = false)
    {
        if (!local && ElevatedBridge.Connected && ElevatedBridge.WindowElevated(GetForegroundWindow())
            && ElevatedBridge.TrySend($"K {code} {(down ? 1 : 0)}")) return;
        INPUT input;
        if (Codes.TryGetValue(code, out var sc))
        {
            var flags = KEYEVENTF_SCANCODE | (down ? 0 : KEYEVENTF_KEYUP) | (sc > 0xFF ? KEYEVENTF_EXTENDEDKEY : 0);
            input = new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = (ushort)(sc & 0xFF), dwFlags = flags, dwExtraInfo = VrTag } } };
        }
        else if (VirtualOnly.TryGetValue(code, out var vk))
            input = new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = down ? 0 : KEYEVENTF_KEYUP, dwExtraInfo = VrTag } } };
        else
        {
            Log.Warn($"Unknown key code {code}");
            return;
        }
        Send(input);
    }

    public static void Text(string text, bool local = false)
    {
        if (!local && ElevatedBridge.Connected && ElevatedBridge.WindowElevated(GetForegroundWindow())
            && ElevatedBridge.TrySend("T " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)))) return;
        var list = new List<INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            foreach (var up in new[] { false, true })
                list.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0), dwExtraInfo = VrTag } },
                });
        }
        if (list.Count > 0 && SendInput((uint)list.Count, list.ToArray(), InputSize) == 0)
            Log.Warn($"SendInput text failed: {Marshal.GetLastWin32Error()}");
    }

    static void Send(INPUT input)
    {
        if (SendInput(1, new[] { input }, InputSize) == 0) Log.Warn($"SendInput key failed: {Marshal.GetLastWin32Error()}");
    }

    // ask the window to switch layout
    public static void SetLayout(IntPtr hwnd, string klid)
    {
        var hkl = LoadKeyboardLayout(klid, KLF_ACTIVATE);
        if (hkl == IntPtr.Zero)
        {
            Log.Warn($"Layout {klid} not installed");
            return;
        }
        if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
    }
}
