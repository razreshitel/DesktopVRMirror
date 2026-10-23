using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Keyboard;

// keyboard overlay surface
public sealed class KeyboardUi : IUiFrontend
{
    readonly KeyboardRenderer _renderer = new();
    UiFonts _fonts = null!;
    UiTheme _theme = UiTheme.Fallback;
    string _appliedTheme = "";
    int _appliedVersion = -1;

    public void Setup(UiSurfaceKind kind)
    {
        _fonts = UiFonts.Load();
        var io = ImGui.GetIO();
        io.FontDefault = _fonts.Regular;
        var style = ImGui.GetStyle();
        style.FontSizeBase = 28f;
        style.WindowPadding = Vector2.Zero;
        style.WindowBorderSize = 0f;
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

    bool _envApplied;

    public void Draw(UiFrame f)
    {
        if (!_envApplied)
        {
            // screenshots: DVRM_UI_KB_FORMAT, DVRM_UI_KB_LANG, DVRM_UI_KB_LAYER=fn|shift
            _envApplied = true;
            var k0 = f.Backend.State.Keyboard;
            var fmt = Environment.GetEnvironmentVariable("DVRM_UI_KB_FORMAT");
            var lng = Environment.GetEnvironmentVariable("DVRM_UI_KB_LANG");
            if (!string.IsNullOrEmpty(fmt) || !string.IsNullOrEmpty(lng))
                f.Backend.SetKeyboard(k0 with { FormatId = fmt ?? k0.FormatId, Language = lng ?? k0.Language });
            var layer = Environment.GetEnvironmentVariable("DVRM_UI_KB_LAYER");
            if (layer == "fn") _renderer.SetLayers(fn: 2, shift: 0);
            else if (layer == "shift") _renderer.SetLayers(fn: 0, shift: 2);
            // DVRM_UI_KB_CAPS=1 shows Caps Lock on
            if (Environment.GetEnvironmentVariable("DVRM_UI_KB_CAPS") == "1") _renderer.SetCaps(true);
            // DVRM_UI_KB_OUTPUT=chat, DVRM_UI_KB_DRAFT=<text>
            if (Environment.GetEnvironmentVariable("DVRM_UI_KB_OUTPUT") == "chat")
                f.Backend.SetKeyboard(f.Backend.State.Keyboard with { Output = KeyboardOutput.VrcChatbox });
            var draft = Environment.GetEnvironmentVariable("DVRM_UI_KB_DRAFT");
            if (!string.IsNullOrEmpty(draft)) f.Backend.TypeText(draft);
            // DVRM_UI_THEME=<id>
            var envTheme = Environment.GetEnvironmentVariable("DVRM_UI_THEME");
            if (!string.IsNullOrEmpty(envTheme)) f.Backend.SetTheme(envTheme);
        }
        var s = f.Backend.State;
        ApplyTheme(s.ThemeId);
        var settings = s.Keyboard;
        var formats = KeyboardData.Formats.All;
        var format = KeyboardData.Formats.Get(settings.FormatId) ?? formats.FirstOrDefault();
        var langs = KeyboardData.Languages.All;
        var lang = KeyboardData.Languages.Get(settings.Language) ?? langs.FirstOrDefault();

        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoNavFocus;
        ImGui.Begin("##keyboard", flags);

        if (format == null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, _theme.Warn);
            ImGui.TextWrapped("Нет форматов клавиатуры: проверьте assets/keyboard/formats");
            ImGui.PopStyleColor();
        }
        else
        {
            // texture aspect follows the format
            var chatbox = KeyboardRenderer.IsChatbox(s);
            var aspect = KeyboardRenderer.AspectHW(format, chatbox);
            if (MathF.Abs(aspect - settings.AspectHW) > 0.003f) f.Backend.SetKeyboard(settings with { AspectHW = aspect });

            var unit = MathF.Min(f.Width / format.WidthU, f.Height / KeyboardRenderer.TotalHeightU(format, chatbox));
            var frame = new KeyboardRenderer.Frame
            {
                Backend = f.Backend,
                State = s,
                T = _theme,
                Fonts = _fonts,
                Format = format,
                Lang = lang,
                Langs = langs,
                Origin = Vector2.Zero,
                Unit = unit,
                Interactive = true,
                Time = f.Time,
            };
            _renderer.Draw(frame);
        }

        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(new Vector2(f.Width, f.Height));
        ImGui.End();
    }
}
