namespace DesktopVRMirror.Keyboard;

// physical web codes + virtual keys
public static class KeyCodes
{
    public const string Fn = "Fn";
    public const string Lang = "Lang";

    static readonly HashSet<string> Modifiers = new() { "ShiftLeft", "ShiftRight", "ControlLeft", "ControlRight", "AltLeft", "AltRight", "MetaLeft", "MetaRight" };

    static readonly Dictionary<string, string> Labels = new()
    {
        ["Escape"] = "Esc", ["Tab"] = "Tab", ["CapsLock"] = "Caps", ["Backspace"] = "Bksp", ["Enter"] = "Enter",
        ["ShiftLeft"] = "Shift", ["ShiftRight"] = "Shift", ["ControlLeft"] = "Ctrl", ["ControlRight"] = "Ctrl",
        ["AltLeft"] = "Alt", ["AltRight"] = "AltGr", ["MetaLeft"] = "Win", ["MetaRight"] = "Win", ["Space"] = "",
        ["ArrowUp"] = "↑", ["ArrowDown"] = "↓", ["ArrowLeft"] = "←", ["ArrowRight"] = "→",
        ["Delete"] = "Del", ["Insert"] = "Ins", ["Home"] = "Home", ["End"] = "End", ["PageUp"] = "PgUp", ["PageDown"] = "PgDn",
        ["PrintScreen"] = "PrtSc", ["ScrollLock"] = "ScrLk", ["Pause"] = "Pause", ["NumLock"] = "Num",
        ["NumpadDivide"] = "/", ["NumpadMultiply"] = "*", ["NumpadSubtract"] = "-", ["NumpadAdd"] = "+", ["NumpadEnter"] = "Enter", ["NumpadDecimal"] = ".",
        ["MediaPlayPause"] = "Play", ["MediaTrackNext"] = "Next", ["MediaTrackPrevious"] = "Prev",
        ["AudioVolumeUp"] = "Vol+", ["AudioVolumeDown"] = "Vol-", ["AudioVolumeMute"] = "Mute",
        [Fn] = "Fn", [Lang] = "Lang", ["Backquote"] = "`", ["IntlBackslash"] = "\\",
    };

    static readonly HashSet<string> Known = Build();

    static HashSet<string> Build()
    {
        var s = new HashSet<string>(Labels.Keys);
        foreach (var m in Modifiers) s.Add(m);
        for (var c = 'A'; c <= 'Z'; c++) s.Add("Key" + c);
        for (var d = 0; d <= 9; d++)
        {
            s.Add("Digit" + d);
            s.Add("Numpad" + d);
        }
        for (var f = 1; f <= 12; f++) s.Add("F" + f);
        foreach (var x in new[] { "Minus", "Equal", "BracketLeft", "BracketRight", "Backslash", "Semicolon", "Quote", "Comma", "Period", "Slash", "ContextMenu" }) s.Add(x);
        return s;
    }

    // editor picker, grouped order
    public static IReadOnlyList<string> All { get; } = Known
        .OrderBy(k => k.StartsWith("Key") && k.Length == 4 ? 0 : k.StartsWith("Digit") ? 1 : k.Length <= 3 && k[0] == 'F' ? 2 : k.StartsWith("Numpad") ? 4 : 3)
        .ThenBy(k => k.Length <= 3 && k[0] == 'F' && int.TryParse(k[1..], out var n) ? n : 0)
        .ThenBy(k => k, StringComparer.Ordinal)
        .ToList();

    public static bool IsKnown(string code) => Known.Contains(code);
    public static bool IsModifier(string code) => Modifiers.Contains(code);
    public static bool IsShift(string code) => code is "ShiftLeft" or "ShiftRight";
    public static bool IsAltGr(string code) => code == "AltRight";
    // sticky OS modifiers
    public static bool IsLatchable(string code) => code is "ControlLeft" or "ControlRight" or "AltLeft" or "MetaLeft" or "MetaRight";

    // default label for non-character keys
    public static string Label(string code)
    {
        if (Labels.TryGetValue(code, out var l)) return l;
        if (code.StartsWith("Numpad", StringComparison.Ordinal) && code.Length == 7) return code[6..];
        if (code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4) return code[3..];
        if (code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6) return code[5..];
        return code;
    }

    // key takes characters from the language table
    public static bool IsCharacterKey(string code) =>
        code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4
        || code.StartsWith("Digit", StringComparison.Ordinal)
        || code is "Backquote" or "Minus" or "Equal" or "BracketLeft" or "BracketRight" or "Backslash" or "Semicolon" or "Quote" or "Comma" or "Period" or "Slash" or "IntlBackslash";

    public static bool IsWide(string code) => code is "Space" or "Enter" or "Backspace" or "Tab" or "CapsLock" or "ShiftLeft" or "ShiftRight";
}
