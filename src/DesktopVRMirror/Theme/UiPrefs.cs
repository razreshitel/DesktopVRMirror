using System.Text.Json;

namespace DesktopVRMirror.Theme;

// frontend-only preferences, %AppData%\DesktopVRMirror\ui.json
public static class UiPrefs
{
    public const float ScaleMin = 0.8f, ScaleMax = 1.5f;

    static readonly object _lock = new();
    static float _scale = 1f;
    static bool _loaded;

    public static int Version { get; private set; }

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopVRMirror", "ui.json");

    public static float Scale
    {
        get
        {
            lock (_lock)
            {
                Load();
                return _scale;
            }
        }
        set
        {
            lock (_lock)
            {
                Load();
                var v = Math.Clamp(value, ScaleMin, ScaleMax);
                if (MathF.Abs(v - _scale) < 0.001f) return;
                _scale = v;
                Version++;
                Save();
            }
        }
    }

    sealed class File
    {
        public float Scale { get; set; } = 1f;
    }

    static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!System.IO.File.Exists(FilePath)) return;
            var f = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(FilePath));
            if (f != null) _scale = Math.Clamp(f.Scale, ScaleMin, ScaleMax);
        }
        catch (Exception ex)
        {
            Log.Warn($"UI prefs load: {ex.Message}");
        }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            System.IO.File.WriteAllText(FilePath, JsonSerializer.Serialize(new File { Scale = _scale }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Warn($"UI prefs save: {ex.Message}");
        }
    }
}
