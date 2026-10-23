using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace DesktopVRMirror.Theme;

// contrast check and saving user themes
public static class ThemeEditor
{
    public const float MinContrast = 4.5f;

    // pairs checked on save
    public static readonly (string Fg, string Bg)[] Pairs =
    {
        (ThemeTokens.Text, ThemeTokens.Panel),
        (ThemeTokens.KeyText, ThemeTokens.KeyBg),
        (ThemeTokens.AccentText, ThemeTokens.Accent),
    };

    public static readonly (string Token, string Title)[] TokenTitles =
    {
        (ThemeTokens.Bg, "Фон"),
        (ThemeTokens.Panel, "Панель"),
        (ThemeTokens.PanelBorder, "Рамка панели"),
        (ThemeTokens.Text, "Текст"),
        (ThemeTokens.TextMuted, "Текст приглушённый"),
        (ThemeTokens.Accent, "Акцент"),
        (ThemeTokens.AccentText, "Текст на акценте"),
        (ThemeTokens.Good, "Хорошо"),
        (ThemeTokens.Warn, "Предупреждение"),
        (ThemeTokens.Bad, "Ошибка"),
        (ThemeTokens.KeyBg, "Клавиша"),
        (ThemeTokens.KeyBgPressed, "Клавиша нажата"),
        (ThemeTokens.KeyText, "Текст клавиши"),
        (ThemeTokens.KeyModBg, "Клавиша-модификатор"),
        (ThemeTokens.Laser, "Лазер"),
        (ThemeTokens.Cursor, "Курсор"),
        (ThemeTokens.ToastBg, "Фон уведомления"),
    };

    static float Channel(float c) => c <= 0.03928f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float Luminance(Vector4 c) => 0.2126f * Channel(c.X) + 0.7152f * Channel(c.Y) + 0.0722f * Channel(c.Z);

    // WCAG ratio, 1..21
    public static float Contrast(Vector4 a, Vector4 b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var hi = MathF.Max(la, lb);
        var lo = MathF.Min(la, lb);
        return (hi + 0.05f) / (lo + 0.05f);
    }

    public static IReadOnlyList<(string Fg, string Bg, float Ratio)> BadPairs(UiTheme t)
    {
        var list = new List<(string, string, float)>();
        foreach (var (fg, bg) in Pairs)
        {
            var r = Contrast(t[fg], t[bg]);
            if (r < MinContrast) list.Add((fg, bg, r));
        }
        return list;
    }

    public static string Hex(Vector4 c)
    {
        static int B(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
        var s = $"#{B(c.X):X2}{B(c.Y):X2}{B(c.Z):X2}";
        return c.W < 0.999f ? s + $"{B(c.W):X2}" : s;
    }

    // ascii id from the name
    public static string IdFor(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(ch);
            else if (ch is ' ' or '-' or '_') sb.Append('-');
            else sb.Append(Translit(ch));
        }
        var id = sb.ToString().Trim('-');
        return id.Length == 0 ? "custom-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) : id;
    }

    static string Translit(char ch)
    {
        const string ru = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
        string[] lat = { "a", "b", "v", "g", "d", "e", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "h", "c", "ch", "sh", "sch", "", "y", "", "e", "yu", "ya" };
        var i = ru.IndexOf(ch);
        return i >= 0 ? lat[i] : "";
    }

    // writes to the user themes folder
    public static string Save(UiTheme t, string name)
    {
        var id = IdFor(name);
        var colors = new Dictionary<string, string>();
        foreach (var tok in ThemeTokens.All) colors[tok] = Hex(t[tok]);
        var doc = new
        {
            id,
            name,
            rounding = t.Rounding,
            panelAlpha = t.PanelAlpha,
            borderWidth = t.BorderWidth,
            colors,
        };
        Directory.CreateDirectory(ThemeStore.UserDir);
        var path = Path.Combine(ThemeStore.UserDir, id + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Log.Info($"Theme saved: {path}");
        ThemeStore.Shared.Reload();
        return id;
    }
}
