using System.Text.Json;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Keyboard;

// one key or a gap in a row
public sealed record KeyItem(string? Code, float W, float H, string? Label)
{
    public bool IsGap => Code == null;
}

public sealed record KeyRow(IReadOnlyList<KeyItem> Items, float GapAfter);

// FN layer target
public sealed record FnTarget(string Code, string? Label, IReadOnlyList<string> With);

public sealed class KeyboardFormat
{
    public string Id { get; }
    public string Name { get; }
    public bool BuiltIn { get; }
    public IReadOnlyList<KeyRow> Rows { get; }
    public IReadOnlyDictionary<string, FnTarget> Fn { get; }
    public float WidthU { get; }
    public float HeightU { get; }

    public KeyboardFormat(string id, string name, bool builtIn, IReadOnlyList<KeyRow> rows, IReadOnlyDictionary<string, FnTarget> fn)
    {
        Id = id;
        Name = name;
        BuiltIn = builtIn;
        Rows = rows;
        Fn = fn;
        var w = 0f;
        var h = 0f;
        foreach (var r in rows)
        {
            var rw = r.Items.Sum(i => i.W);
            w = MathF.Max(w, rw);
            h += 1f + r.GapAfter;
        }
        WidthU = w;
        HeightU = h;
    }
}

public sealed class KeyboardLanguage
{
    public string Id { get; }
    public string Name { get; }
    public string Label { get; }
    public string Klid { get; }
    public TextMode Mode { get; }
    public bool BuiltIn { get; }
    // layers: normal, shift, altgr, shift+altgr
    public IReadOnlyDictionary<string, string[]> Keys { get; }

    public KeyboardLanguage(string id, string name, string label, string klid, TextMode mode, bool builtIn, IReadOnlyDictionary<string, string[]> keys)
    {
        Id = id;
        Name = name;
        Label = label;
        Klid = klid;
        Mode = mode;
        BuiltIn = builtIn;
        Keys = keys;
    }

    public string? Char(string code, int layer)
    {
        if (!Keys.TryGetValue(code, out var layers) || layers.Length == 0) return null;
        if (layer < layers.Length && !string.IsNullOrEmpty(layers[layer])) return layers[layer];
        // altgr layers fall back to base ones
        return layer >= 2 ? Char(code, layer - 2) : null;
    }
}

public sealed record LoadError(string File, int Line, string Message);

// built-in + user json, hot reload, last good kept
public sealed class KeyboardStore<T> where T : class
{
    readonly string _builtInDir;
    readonly string _userDir;
    readonly Func<string, string, bool, T> _parse;
    readonly Func<T, string> _idOf;
    readonly object _lock = new();
    readonly Dictionary<string, (T Item, bool BuiltIn)> _items = new();
    readonly Dictionary<string, DateTime> _stamps = new();
    readonly Dictionary<string, LoadError> _errors = new();
    long _lastScan = -10000;
    IReadOnlyList<T> _all = Array.Empty<T>();
    IReadOnlyList<LoadError> _errorList = Array.Empty<LoadError>();

    public int Version { get; private set; }

    public KeyboardStore(string builtInDir, string userDir, Func<string, string, bool, T> parse, Func<T, string> idOf)
    {
        _builtInDir = builtInDir;
        _userDir = userDir;
        _parse = parse;
        _idOf = idOf;
    }

    public IReadOnlyList<T> All
    {
        get
        {
            Refresh();
            return _all;
        }
    }

    public IReadOnlyList<LoadError> Errors
    {
        get
        {
            Refresh();
            return _errorList;
        }
    }

    public T? Get(string? id)
    {
        Refresh();
        if (id == null) return null;
        lock (_lock) return _items.TryGetValue(id, out var e) ? e.Item : null;
    }

    // polls stamps every 1.5 s
    public void Refresh(bool force = false)
    {
        var now = Environment.TickCount64;
        if (!force && now - _lastScan < 1500) return;
        lock (_lock)
        {
            _lastScan = now;
            var changed = false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (dir, builtIn) in new[] { (_builtInDir, true), (_userDir, false) })
            {
                string[] files;
                try
                {
                    files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json") : Array.Empty<string>();
                }
                catch (Exception ex)
                {
                    Log.Warn($"Keyboard dir {dir}: {ex.Message}");
                    continue;
                }
                foreach (var f in files)
                {
                    seen.Add(f);
                    DateTime stamp;
                    try { stamp = File.GetLastWriteTimeUtc(f); }
                    catch { continue; }
                    if (_stamps.TryGetValue(f, out var old) && old == stamp) continue;
                    _stamps[f] = stamp;
                    changed = true;
                    LoadFile(f, builtIn);
                }
            }
            foreach (var gone in _stamps.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _stamps.Remove(gone);
                _errors.Remove(gone);
                changed = true;
            }
            if (!changed && !force) return;
            Rebuild(seen);
        }
    }

    void LoadFile(string path, bool builtIn)
    {
        try
        {
            var json = File.ReadAllText(path);
            var item = _parse(path, json, builtIn);
            var id = _idOf(item);
            if (string.IsNullOrWhiteSpace(id)) throw new FormatException("пустой id");
            // user file overrides built-in
            if (_items.TryGetValue(id, out var existing) && existing.BuiltIn == builtIn || !_items.ContainsKey(id) || !builtIn)
                _items[id] = (item, builtIn);
            _errors.Remove(path);
            Log.Info($"Keyboard file loaded: {path}");
        }
        catch (JsonException ex)
        {
            _errors[path] = new LoadError(path, (int)(ex.LineNumber ?? 0) + 1, ex.Message.Split(" Path:")[0].Split(" LineNumber:")[0]);
            Log.Warn($"Keyboard file {path}: {ex.Message}");
        }
        catch (Exception ex)
        {
            _errors[path] = new LoadError(path, 0, ex.Message);
            Log.Warn($"Keyboard file {path}: {ex.Message}");
        }
    }

    void Rebuild(HashSet<string> seen)
    {
        // numeric ids in number order
        _all = _items.Values
            .OrderBy(e => e.BuiltIn ? 0 : 1)
            .ThenBy(e => int.TryParse(_idOf(e.Item), out var n) ? n : int.MaxValue)
            .ThenBy(e => _idOf(e.Item), StringComparer.OrdinalIgnoreCase)
            .Select(e => e.Item).ToList();
        _errorList = _errors.Values.OrderBy(e => e.File).ToList();
        Version++;
    }
}

public static class KeyboardData
{
    static readonly JsonDocumentOptions DocOpts = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string BuiltInDir => Path.Combine(AppContext.BaseDirectory, "assets", "keyboard");
    public static string UserDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopVRMirror", "keyboard");

    public static readonly KeyboardStore<KeyboardFormat> Formats = new(
        Path.Combine(BuiltInDir, "formats"), Path.Combine(UserDir, "formats"), ParseFormat, f => f.Id);

    public static readonly KeyboardStore<KeyboardLanguage> Languages = new(
        Path.Combine(BuiltInDir, "languages"), Path.Combine(UserDir, "languages"), ParseLanguage, l => l.Id);

    public static IReadOnlyList<LoadError> AllErrors => Formats.Errors.Concat(Languages.Errors).ToList();

    static string Str(JsonElement e, string name, string? fallback = null)
    {
        if (e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String) return p.GetString() ?? fallback ?? "";
        if (fallback != null) return fallback;
        throw new FormatException($"нет поля \"{name}\"");
    }

    static KeyboardFormat ParseFormat(string path, string json, bool builtIn)
    {
        using var doc = JsonDocument.Parse(json, DocOpts);
        var root = doc.RootElement;
        var id = Str(root, "id", Path.GetFileNameWithoutExtension(path));
        var name = Str(root, "name", id);
        if (!root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array) throw new FormatException("нет массива \"rows\"");
        var rows = new List<KeyRow>();
        var rowIndex = 0;
        foreach (var rowEl in rowsEl.EnumerateArray())
        {
            rowIndex++;
            var gapAfter = rowEl.TryGetProperty("gapAfter", out var ga) && ga.ValueKind == JsonValueKind.Number ? (float)ga.GetDouble() : 0f;
            if (!rowEl.TryGetProperty("keys", out var keysEl) || keysEl.ValueKind != JsonValueKind.Array) throw new FormatException($"ряд {rowIndex}: нет массива \"keys\"");
            var items = new List<KeyItem>();
            foreach (var k in keysEl.EnumerateArray())
            {
                if (k.TryGetProperty("gap", out var g) && g.ValueKind == JsonValueKind.Number)
                {
                    items.Add(new KeyItem(null, (float)g.GetDouble(), 1f, null));
                    continue;
                }
                var code = Str(k, "code", "");
                if (code.Length == 0) throw new FormatException($"ряд {rowIndex}: клавиша без \"code\"");
                if (!KeyCodes.IsKnown(code)) throw new FormatException($"ряд {rowIndex}: неизвестная клавиша \"{code}\"");
                var w = k.TryGetProperty("w", out var we) && we.ValueKind == JsonValueKind.Number ? (float)we.GetDouble() : 1f;
                var h = k.TryGetProperty("h", out var he) && he.ValueKind == JsonValueKind.Number ? (float)he.GetDouble() : 1f;
                if (w <= 0 || h <= 0) throw new FormatException($"ряд {rowIndex}: размер клавиши {code} должен быть больше нуля");
                var label = k.TryGetProperty("label", out var le) && le.ValueKind == JsonValueKind.String ? le.GetString() : null;
                items.Add(new KeyItem(code, w, h, label));
            }
            rows.Add(new KeyRow(items, gapAfter));
        }
        if (rows.Count == 0) throw new FormatException("формат без рядов");
        var fn = new Dictionary<string, FnTarget>();
        if (root.TryGetProperty("fn", out var fnEl) && fnEl.ValueKind == JsonValueKind.Object)
            foreach (var p in fnEl.EnumerateObject())
            {
                if (!KeyCodes.IsKnown(p.Name)) throw new FormatException($"fn: неизвестная клавиша \"{p.Name}\"");
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    var target = p.Value.GetString() ?? "";
                    if (!KeyCodes.IsKnown(target)) throw new FormatException($"fn {p.Name}: неизвестная клавиша \"{target}\"");
                    fn[p.Name] = new FnTarget(target, null, Array.Empty<string>());
                }
                else if (p.Value.ValueKind == JsonValueKind.Object)
                {
                    var target = Str(p.Value, "code");
                    if (!KeyCodes.IsKnown(target)) throw new FormatException($"fn {p.Name}: неизвестная клавиша \"{target}\"");
                    var label = p.Value.TryGetProperty("label", out var le) && le.ValueKind == JsonValueKind.String ? le.GetString() : null;
                    var with = new List<string>();
                    if (p.Value.TryGetProperty("with", out var we) && we.ValueKind == JsonValueKind.Array)
                        foreach (var m in we.EnumerateArray())
                        {
                            var mc = m.GetString() ?? "";
                            if (!KeyCodes.IsModifier(mc)) throw new FormatException($"fn {p.Name}: \"{mc}\" не модификатор");
                            with.Add(mc);
                        }
                    fn[p.Name] = new FnTarget(target, label, with);
                }
                else throw new FormatException($"fn {p.Name}: ожидалась строка или объект");
            }
        return new KeyboardFormat(id, name, builtIn, rows, fn);
    }

    static KeyboardLanguage ParseLanguage(string path, string json, bool builtIn)
    {
        using var doc = JsonDocument.Parse(json, DocOpts);
        var root = doc.RootElement;
        var id = Str(root, "id", Path.GetFileNameWithoutExtension(path));
        var name = Str(root, "name", id);
        var label = Str(root, "label", id.ToUpperInvariant());
        var klid = Str(root, "klid", "");
        var modeStr = Str(root, "mode", "unicode");
        var mode = modeStr.Equals("scancode", StringComparison.OrdinalIgnoreCase) ? TextMode.Scancode : TextMode.Unicode;
        if (!root.TryGetProperty("keys", out var keysEl) || keysEl.ValueKind != JsonValueKind.Object) throw new FormatException("нет объекта \"keys\"");
        var keys = new Dictionary<string, string[]>();
        foreach (var p in keysEl.EnumerateObject())
        {
            if (!KeyCodes.IsKnown(p.Name)) throw new FormatException($"keys: неизвестная клавиша \"{p.Name}\"");
            if (p.Value.ValueKind != JsonValueKind.Array) throw new FormatException($"keys {p.Name}: ожидался массив слоёв");
            var layers = p.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "").ToArray();
            if (layers.Length == 0 || layers.Length > 4) throw new FormatException($"keys {p.Name}: от 1 до 4 слоёв");
            keys[p.Name] = layers;
        }
        if (keys.Count == 0) throw new FormatException("язык без клавиш");
        return new KeyboardLanguage(id, name, label, klid, mode, builtIn, keys);
    }
}

// per-language text mode override, frontend file
public static class KeyboardPrefs
{
    static readonly object _lock = new();
    static Dictionary<string, TextMode>? _modes;

    static string FilePath => Path.Combine(KeyboardData.UserDir, "modes.json");

    public static TextMode ModeOf(KeyboardLanguage lang)
    {
        lock (_lock)
        {
            Load();
            return _modes!.TryGetValue(lang.Id, out var m) ? m : lang.Mode;
        }
    }

    public static void SetMode(string langId, TextMode mode)
    {
        lock (_lock)
        {
            Load();
            _modes![langId] = mode;
            try
            {
                Directory.CreateDirectory(KeyboardData.UserDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_modes.ToDictionary(k => k.Key, v => v.Value.ToString().ToLowerInvariant()),
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                Log.Warn($"Keyboard modes save: {ex.Message}");
            }
        }
    }

    static void Load()
    {
        if (_modes != null) return;
        _modes = new Dictionary<string, TextMode>();
        try
        {
            if (!File.Exists(FilePath)) return;
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
            if (raw == null) return;
            foreach (var (k, v) in raw)
                _modes[k] = v.Equals("scancode", StringComparison.OrdinalIgnoreCase) ? TextMode.Scancode : TextMode.Unicode;
        }
        catch (Exception ex)
        {
            Log.Warn($"Keyboard modes load: {ex.Message}");
        }
    }
}
