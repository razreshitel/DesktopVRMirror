using System.Globalization;
using System.Numerics;

namespace DesktopVRMirror.Theme;

public static class ThemeTokens
{
    public const string Bg = "bg";
    public const string Panel = "panel";
    public const string PanelBorder = "panelBorder";
    public const string Text = "text";
    public const string TextMuted = "textMuted";
    public const string Accent = "accent";
    public const string AccentText = "accentText";
    public const string Good = "good";
    public const string Warn = "warn";
    public const string Bad = "bad";
    public const string KeyBg = "keyBg";
    public const string KeyBgPressed = "keyBgPressed";
    public const string KeyText = "keyText";
    public const string KeyModBg = "keyModBg";
    public const string Laser = "laser";
    public const string Cursor = "cursor";
    public const string ToastBg = "toastBg";

    public static readonly string[] All =
    {
        Bg, Panel, PanelBorder, Text, TextMuted, Accent, AccentText, Good, Warn, Bad,
        KeyBg, KeyBgPressed, KeyText, KeyModBg, Laser, Cursor, ToastBg,
    };
}

public sealed class UiTheme
{
    public string Id { get; }
    public string Name { get; }
    public float Rounding { get; }
    public float PanelAlpha { get; }
    public bool BuiltIn { get; }
    public IReadOnlyDictionary<string, Vector4> Colors { get; }
    // panel border, px
    public float BorderWidth { get; init; } = 1f;

    // picker position
    public int Order { get; init; } = 100;

    public UiTheme(string id, string name, float rounding, float panelAlpha, bool builtIn, IReadOnlyDictionary<string, Vector4> colors)
    {
        Id = id;
        Name = name;
        Rounding = rounding;
        PanelAlpha = panelAlpha;
        BuiltIn = builtIn;
        Colors = colors;
    }

    public Vector4 this[string token] => Colors.TryGetValue(token, out var c) ? c : Fallback.Colors[token];

    public Vector4 Bg => this[ThemeTokens.Bg];
    public Vector4 Panel => this[ThemeTokens.Panel];
    public Vector4 PanelBorder => this[ThemeTokens.PanelBorder];
    public Vector4 Text => this[ThemeTokens.Text];
    public Vector4 TextMuted => this[ThemeTokens.TextMuted];
    public Vector4 Accent => this[ThemeTokens.Accent];
    public Vector4 AccentText => this[ThemeTokens.AccentText];
    public Vector4 Good => this[ThemeTokens.Good];
    public Vector4 Warn => this[ThemeTokens.Warn];
    public Vector4 Bad => this[ThemeTokens.Bad];
    public Vector4 KeyBg => this[ThemeTokens.KeyBg];
    public Vector4 KeyBgPressed => this[ThemeTokens.KeyBgPressed];
    public Vector4 KeyText => this[ThemeTokens.KeyText];
    public Vector4 KeyModBg => this[ThemeTokens.KeyModBg];
    public Vector4 Laser => this[ThemeTokens.Laser];
    public Vector4 Cursor => this[ThemeTokens.Cursor];
    public Vector4 ToastBg => this[ThemeTokens.ToastBg];

    // hardcoded graphite
    public static readonly UiTheme Fallback = new("graphite", "Графит", 8f, 1f, true, new Dictionary<string, Vector4>
    {
        [ThemeTokens.Bg] = Hex("#15171B"),
        [ThemeTokens.Panel] = Hex("#23262C"),
        [ThemeTokens.PanelBorder] = Hex("#34383F"),
        [ThemeTokens.Text] = Hex("#ECEEF1"),
        [ThemeTokens.TextMuted] = Hex("#9AA1AB"),
        [ThemeTokens.Accent] = Hex("#3B82F6"),
        [ThemeTokens.AccentText] = Hex("#FFFFFF"),
        [ThemeTokens.Good] = Hex("#3DBB6E"),
        [ThemeTokens.Warn] = Hex("#E0A82E"),
        [ThemeTokens.Bad] = Hex("#E5484D"),
        [ThemeTokens.KeyBg] = Hex("#2E3238"),
        [ThemeTokens.KeyBgPressed] = Hex("#3B82F6"),
        [ThemeTokens.KeyText] = Hex("#ECEEF1"),
        [ThemeTokens.KeyModBg] = Hex("#3A3F47"),
        [ThemeTokens.Laser] = Hex("#3B82F6"),
        [ThemeTokens.Cursor] = Hex("#FFFFFF"),
        [ThemeTokens.ToastBg] = Hex("#2A2E35"),
    });

    // "#RRGGBB" or "#RRGGBBAA"
    public static Vector4 Hex(string s)
    {
        if (!TryHex(s, out var v)) throw new FormatException($"Bad color '{s}'");
        return v;
    }

    public static bool TryHex(string? s, out Vector4 v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var h = s.Trim().TrimStart('#');
        if (h.Length != 6 && h.Length != 8) return false;
        if (!uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)) return false;
        if (h.Length == 6) n = (n << 8) | 0xFF;
        v = new Vector4(
            ((n >> 24) & 0xFF) / 255f,
            ((n >> 16) & 0xFF) / 255f,
            ((n >> 8) & 0xFF) / 255f,
            (n & 0xFF) / 255f);
        return true;
    }

    public static Vector4 Mix(Vector4 a, Vector4 b, float t) => Vector4.Lerp(a, b, Math.Clamp(t, 0f, 1f));

    public static Vector4 WithAlpha(Vector4 c, float a) => new(c.X, c.Y, c.Z, a);
}
