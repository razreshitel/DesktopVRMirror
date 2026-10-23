using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopVRMirror.Theme;

// built-in + user themes
public sealed class ThemeStore
{
    public static readonly ThemeStore Shared = new();

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    IReadOnlyList<UiTheme> _themes = new[] { UiTheme.Fallback };
    bool _loaded;
    readonly object _lock = new();

    // bumps on reload
    public int Version { get; private set; }

    public static string BuiltInDir => Path.Combine(AppContext.BaseDirectory, "assets", "themes");
    public static string UserDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopVRMirror", "themes");

    public IReadOnlyList<UiTheme> All
    {
        get
        {
            EnsureLoaded();
            return _themes;
        }
    }

    public UiTheme Get(string? id)
    {
        EnsureLoaded();
        var list = _themes;
        if (!string.IsNullOrEmpty(id))
            foreach (var t in list)
                if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
        foreach (var t in list)
            if (t.Id == UiTheme.Fallback.Id) return t;
        return list.Count > 0 ? list[0] : UiTheme.Fallback;
    }

    public void Reload()
    {
        lock (_lock)
        {
            _themes = Load();
            _loaded = true;
            Version++;
        }
    }

    void EnsureLoaded()
    {
        if (_loaded) return;
        Reload();
    }

    static IReadOnlyList<UiTheme> Load()
    {
        var byId = new Dictionary<string, UiTheme>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var t in LoadDir(BuiltInDir, true).Concat(LoadDir(UserDir, false)))
        {
            if (!byId.ContainsKey(t.Id)) order.Add(t.Id);
            byId[t.Id] = t;
        }
        if (!byId.ContainsKey(UiTheme.Fallback.Id))
        {
            byId[UiTheme.Fallback.Id] = UiTheme.Fallback;
            order.Insert(0, UiTheme.Fallback.Id);
        }
        return order.Select(id => byId[id]).ToList();
    }

    static IEnumerable<UiTheme> LoadDir(string dir, bool builtIn)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(dir)) return Array.Empty<UiTheme>();
            files = Directory.GetFiles(dir, "*.json");
        }
        catch (Exception ex)
        {
            Log.Warn($"Themes dir {dir}: {ex.Message}");
            return Array.Empty<UiTheme>();
        }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var list = new List<UiTheme>();
        foreach (var f in files)
        {
            var t = LoadFile(f, builtIn);
            if (t != null) list.Add(t);
        }
        // "order" field, then file name
        return list.OrderBy(t => t.Order).ToList();
    }

    static UiTheme? LoadFile(string path, bool builtIn)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<ThemeFile>(File.ReadAllText(path), JsonOpts);
            if (dto == null) return null;
            var id = string.IsNullOrWhiteSpace(dto.Id) ? Path.GetFileNameWithoutExtension(path) : dto.Id.Trim();
            var name = string.IsNullOrWhiteSpace(dto.Name) ? id : dto.Name.Trim();
            var colors = new Dictionary<string, Vector4>(UiTheme.Fallback.Colors);
            if (dto.Colors != null)
                foreach (var (k, v) in dto.Colors)
                {
                    if (UiTheme.TryHex(v, out var c)) colors[k] = c;
                    else Log.Warn($"Theme {path}: bad color {k}={v}");
                }
            foreach (var tok in ThemeTokens.All)
                if (dto.Colors == null || !dto.Colors.ContainsKey(tok))
                    Log.Warn($"Theme {path}: token {tok} missing, using graphite");
            var rounding = Math.Clamp(dto.Rounding ?? UiTheme.Fallback.Rounding, 0f, 24f);
            var alpha = Math.Clamp(dto.PanelAlpha ?? UiTheme.Fallback.PanelAlpha, 0.1f, 1f);
            var border = Math.Clamp(dto.BorderWidth ?? 1f, 0f, 6f);
            return new UiTheme(id, name, rounding, alpha, builtIn, colors) { BorderWidth = border, Order = dto.Order ?? 100 };
        }
        catch (Exception ex)
        {
            Log.Warn($"Theme {path}: {ex.Message}");
            return null;
        }
    }

    sealed class ThemeFile
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("rounding")] public float? Rounding { get; set; }
        [JsonPropertyName("panelAlpha")] public float? PanelAlpha { get; set; }
        [JsonPropertyName("borderWidth")] public float? BorderWidth { get; set; }
        [JsonPropertyName("order")] public int? Order { get; set; }
        [JsonPropertyName("colors")] public Dictionary<string, string>? Colors { get; set; }
    }
}
