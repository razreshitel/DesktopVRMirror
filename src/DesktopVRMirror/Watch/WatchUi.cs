using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Watch;

// wrist watch surface
public sealed class WatchUi : IUiFrontend
{
    const double WheelCooldown = 0.35;

    readonly WatchRenderer _renderer = new();
    UiFonts _fonts = null!;
    UiTheme _theme = UiTheme.Fallback;
    string _appliedTheme = "";
    int _appliedVersion = -1;
    double _lastWheel = -10;
    bool _envTheme;

    public void Setup(UiSurfaceKind kind)
    {
        _fonts = UiFonts.Load();
        var io = ImGui.GetIO();
        io.FontDefault = _fonts.Regular;
        var style = ImGui.GetStyle();
        style.FontSizeBase = 24f;
        style.WindowPadding = Vector2.Zero;
        style.WindowBorderSize = 0f;
        style.ScrollbarSize = 10f;
        ApplyTheme(AppState.Empty.ThemeId);
    }

    void ApplyTheme(string id)
    {
        var store = ThemeStore.Shared;
        if (id == _appliedTheme && store.Version == _appliedVersion) return;
        _theme = store.Get(id);
        _appliedTheme = id;
        _appliedVersion = store.Version;
        ImGuiTheme.Apply(_theme, ImGui.GetStyle());
    }

    public void Draw(UiFrame f)
    {
        WatchPresets.EnsureInitialized(f.Backend);
        if (!_envTheme)
        {
            // screenshots: DVRM_UI_THEME=<id>
            _envTheme = true;
            var envTheme = Environment.GetEnvironmentVariable("DVRM_UI_THEME");
            if (!string.IsNullOrEmpty(envTheme)) f.Backend.SetTheme(envTheme);
        }
        var s = f.Backend.State;
        var w = s.Watch;
        ApplyTheme(w.ThemeId ?? s.ThemeId);

        var pages = w.Pages;
        var page = pages.Count == 0 ? 0 : Math.Clamp(s.WatchStatus.Page, 0, pages.Count - 1);
        var widgets = pages.Count == 0 ? Array.Empty<WatchWidget>() : pages[page].Widgets;
        var cols = Math.Max(1, widgets.Count > 0 ? widgets.Max(x => x.X + x.W) : w.Cols);
        var rows = Math.Max(1, widgets.Count > 0 ? widgets.Max(x => x.Y + x.H) : w.Rows);
        var cell = MathF.Min(f.Width / cols, f.Height / rows);

        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoNavFocus;
        ImGui.Begin("##watch", flags);

        var frame = new WatchRenderer.Frame
        {
            Backend = f.Backend,
            State = s,
            T = _theme,
            Fonts = _fonts,
            Origin = Vector2.Zero,
            Cell = cell,
            Interactive = true,
            Time = f.Time,
        };

        if (_renderer.PickerOpen && w.Clickable)
            _renderer.DrawPicker(frame, new Vector2(f.Width, f.Height));
        else
        {
            _renderer.PickerOpen = false;
            if (widgets.Count == 0) WatchRenderer.DrawEmpty(frame, cols, rows);
            else _renderer.Draw(frame, widgets);
            if (pages.Count > 1)
            {
                DrawDots(frame, pages.Count, page, new Vector2(cols * cell, rows * cell));
                HandleWheel(f, page, pages.Count);
            }
        }

        // keep root at full size
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(new Vector2(f.Width, f.Height));
        ImGui.End();
    }

    static void DrawDots(WatchRenderer.Frame f, int count, int current, Vector2 size)
    {
        var dl = ImGui.GetWindowDrawList();
        var r = MathF.Max(2f, f.Cell * 0.035f);
        var step = r * 3.2f;
        var totalW = step * (count - 1) + r * 2;
        var cy = size.Y - f.Cell * 0.1f;
        var x0 = (size.X - totalW) / 2f + r;
        var padX = r * 2f;
        var padY = r * 1.4f;
        dl.AddRectFilled(new Vector2(x0 - r - padX, cy - r - padY), new Vector2(x0 - r + totalW + padX, cy + r + padY),
            ImGuiTheme.U32(UiTheme.WithAlpha(f.T.ToastBg, 0.9f)), r + padY);
        for (var i = 0; i < count; i++)
            dl.AddCircleFilled(new Vector2(x0 + i * step, cy), r, ImGuiTheme.U32(i == current ? f.T.Accent : f.T.TextMuted));
    }

    // stick scroll switches page
    void HandleWheel(UiFrame f, int page, int count)
    {
        var wheel = ImGui.GetIO().MouseWheel;
        if (MathF.Abs(wheel) < 0.1f || f.Time - _lastWheel < WheelCooldown) return;
        _lastWheel = f.Time;
        var next = wheel < 0 ? page + 1 : page - 1;
        if (next < 0) next = count - 1;
        if (next >= count) next = 0;
        if (next != page) f.Backend.SetWatchPage(next);
    }
}
