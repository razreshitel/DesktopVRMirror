using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Config;

class OverlaySettings
{
    public bool Enabled { get; set; }
    public float Width { get; set; } = 2f;
    public float Alpha { get; set; } = 1f;
    public float Curvature { get; set; }
    public CropRect Crop { get; set; } = CropRect.Full;
    public bool Cursor { get; set; } = true;
    public bool Locked { get; set; }
    public bool ClickThrough { get; set; }
    public AnchorKind Anchor { get; set; } = AnchorKind.World;
    public HandPreset Preset { get; set; }
    public bool WristTurnOnly { get; set; } = true;
    public float WristAngle { get; set; } = 45f;

    // stacking, higher is on top
    public long Order { get; set; }

    // menu position, 0 unset
    public long MenuOrder { get; set; }

    // in the active list but not shown
    public bool Hidden { get; set; }

    public bool GazeFade { get; set; }
    public float GazeFadeMin { get; set; } = 0.15f;
    public float[]? Position { get; set; }
    public float[]? Rotation { get; set; }

    [JsonIgnore]
    public Matrix4x4 Transform
    {
        get
        {
            var p = Position is { Length: 3 } a ? new Vector3(a[0], a[1], a[2]) : Vector3.Zero;
            var r = Rotation is { Length: 4 } b ? new Quaternion(b[0], b[1], b[2], b[3]) : Quaternion.Identity;
            return Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
        }
        set
        {
            Matrix4x4.Decompose(value, out _, out var r, out var p);
            Position = new[] { p.X, p.Y, p.Z };
            Rotation = new[] { r.X, r.Y, r.Z, r.W };
        }
    }
}

sealed class WindowOverlaySettings : OverlaySettings
{
    public string Process { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Title { get; set; } = "";
}

sealed class SavedLayout
{
    public string Name { get; set; } = "";
    public DateTime SavedAt { get; set; }
    public List<string> AutoForApps { get; set; } = new();
    public Dictionary<string, OverlaySettings> Monitors { get; set; } = new();
    public Dictionary<string, WindowOverlaySettings> Windows { get; set; } = new();
}

sealed class Settings
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "midnight";
    public bool AllLocked { get; set; }
    public bool AllClickThrough { get; set; }
    // only windows, back after only game
    public bool BlockRestore { get; set; }
    public Dictionary<string, OverlaySettings> Monitors { get; set; } = new();
    public Dictionary<string, WindowOverlaySettings> Windows { get; set; } = new();

    // recenter frame: yaw rad, x, z
    public float[]? SpaceOrigin { get; set; }
    // raw to standing when world poses saved
    public float[]? WorldFrame { get; set; }
    public InputOptions Input { get; set; } = InputOptions.Default;
    public bool InteractMode { get; set; }
    public WatchSettings Watch { get; set; } = WatchSettings.Default;
    public KeyboardSettings Keyboard { get; set; } = KeyboardSettings.Default;
    public QualitySettings Quality { get; set; } = QualitySettings.Default;
    public List<SavedLayout> Layouts { get; set; } = new();
    public string? ActiveLayout { get; set; }
    public MonitorSettings Monitor { get; set; } = MonitorSettings.Default;
    public List<NamedWatchPreset> WatchPresets { get; set; } = new();
    public bool AllHidden { get; set; }
    // null: never chosen
    public bool? SteamVrAutostart { get; set; }
    // SlimeVR outputs before tracking off
    public Slime.SlimeOutputs? SlimeOff { get; set; }
    public RoomSettings Room { get; set; } = RoomSettings.Default;
    // raw tracking space, null: SteamVR floor
    public float? RoomFloor { get; set; }
    // x, z pairs per stroke
    public List<float[]> RoomStrokes { get; set; } = new();
}

sealed class SettingsStore
{
    // Vector3 keeps X/Y/Z in fields
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        IncludeFields = true,
        Converters = { new JsonStringEnumConverter() },
    };

    long _dirtyAt;
    public Settings Value { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
            {
                var text = File.ReadAllText(Paths.SettingsFile);
                Value = JsonSerializer.Deserialize<Settings>(text, Json) ?? new();
                // old line mode: height 0
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("Room", out var room) && room.TryGetProperty("Walls", out var walls) && walls.ValueKind == JsonValueKind.False)
                    Value.Room = Value.Room with { Height = 0 };
            }
        }
        catch (Exception ex)
        {
            Log.Error("Settings load, using defaults", ex);
            try { File.Copy(Paths.SettingsFile, Paths.SettingsFile + ".broken", true); } catch { }
            Value = new();
        }
    }

    public void MarkDirty()
    {
        if (_dirtyAt == 0) _dirtyAt = Environment.TickCount64;
    }

    // debounced save
    public void Tick(bool force = false)
    {
        if (_dirtyAt == 0) return;
        if (!force && Environment.TickCount64 - _dirtyAt < 1000) return;
        _dirtyAt = 0;
        try
        {
            var tmp = Paths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Value, Json));
            File.Move(tmp, Paths.SettingsFile, true);
        }
        catch (Exception ex)
        {
            Log.Error("Settings save", ex);
        }
    }
}
