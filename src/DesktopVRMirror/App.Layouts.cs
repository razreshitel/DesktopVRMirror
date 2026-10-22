using System.Text;
using System.Text.Json;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using Valve.VR;

namespace DesktopVRMirror;

// layouts and per-app profiles, VR thread
sealed partial class App
{
    VrAppInfo? _currentApp;
    long _appCheckAt;

    static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SettingsStore.Json), SettingsStore.Json)!;

    public void SaveLayout(string name) => Post(() =>
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var s = _settings.Value;
        var old = s.Layouts.FirstOrDefault(l => l.Name == name);
        s.Layouts.RemoveAll(l => l.Name == name);
        s.Layouts.Add(new SavedLayout
        {
            Name = name,
            SavedAt = DateTime.Now,
            AutoForApps = old?.AutoForApps ?? new(),
            Monitors = Clone(s.Monitors),
            Windows = Clone(s.Windows),
        });
        s.ActiveLayout = name;
        _settings.MarkDirty();
        Log.Info($"Layout saved: {name}");
    });

    public void LoadLayout(string name) => Post(() => LoadLayoutNow(name));

    void LoadLayoutNow(string name)
    {
        var s = _settings.Value;
        var l = s.Layouts.FirstOrDefault(x => x.Name == name);
        if (l == null) return;
        s.Monitors = Clone(l.Monitors);
        s.Windows = Clone(l.Windows);
        s.ActiveLayout = name;
        _bound.Clear();
        _selected = null;
        RefreshSources(true);
        _overlays?.MarkAllDirty();
        _settings.MarkDirty();
        Log.Info($"Layout loaded: {name}");
    }

    public void DeleteLayout(string name) => Post(() =>
    {
        _settings.Value.Layouts.RemoveAll(l => l.Name == name);
        if (_settings.Value.ActiveLayout == name) _settings.Value.ActiveLayout = null;
        _settings.MarkDirty();
    });

    public void SetAutoLayout(string appKey, string? layoutName) => Post(() =>
    {
        foreach (var l in _settings.Value.Layouts)
        {
            l.AutoForApps.Remove(appKey);
            if (l.Name == layoutName) l.AutoForApps.Add(appKey);
        }
        _settings.MarkDirty();
    });

    void NextLayout()
    {
        var list = _settings.Value.Layouts;
        if (list.Count == 0) return;
        var i = list.FindIndex(l => l.Name == _settings.Value.ActiveLayout);
        LoadLayoutNow(list[(i + 1) % list.Count].Name);
    }

    // scene app changes load its layout
    void CheckCurrentApp()
    {
        var now = Environment.TickCount64;
        if (now < _appCheckAt) return;
        _appCheckAt = now + 2000;
        var app = SceneApp();
        if (app?.AppKey == _currentApp?.AppKey) return;
        _currentApp = app;
        Log.Info($"Scene app: {app?.AppKey ?? "none"} ({app?.Name})");
        if (app == null) return;
        var layout = _settings.Value.Layouts.FirstOrDefault(l => l.AutoForApps.Contains(app.AppKey));
        if (layout != null && layout.Name != _settings.Value.ActiveLayout) LoadLayoutNow(layout.Name);
    }

    static VrAppInfo? SceneApp()
    {
        var pid = ScenePid();
        if (pid == 0) return null;
        var sb = new StringBuilder(256);
        if (OpenVR.Applications.GetApplicationKeyByProcessId(pid, sb, 256) != EVRApplicationError.None) return null;
        var key = sb.ToString();
        var err = EVRApplicationError.None;
        var name = new StringBuilder(256);
        OpenVR.Applications.GetApplicationPropertyString(key, EVRApplicationProperty.Name_String, name, 256, ref err);
        return new VrAppInfo(key, err == EVRApplicationError.None && name.Length > 0 ? name.ToString() : key);
    }

    IReadOnlyList<LayoutInfo> LayoutInfos() => _settings.Value.Layouts
        .Select(l => new LayoutInfo(l.Name, l.Monitors.Count(m => m.Value.Enabled), l.Windows.Count, l.SavedAt) { AutoForApps = l.AutoForApps.ToList() })
        .ToList();
}
