using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// settings shell: nav + pages
public sealed class SettingsUi : IUiFrontend
{
    enum Page { Active, Add, Layouts, Watch, Monitor, Slime, Room, Keyboard, Input, Quality, Appearance }

    static readonly (Page Page, string Title)[] Nav =
    {
        (Page.Active, "Активные"),
        (Page.Add, "Новые"),
        (Page.Layouts, "Пресеты"),
        (Page.Watch, "Часы"),
        (Page.Monitor, "Мониторинг"),
        (Page.Slime, "SlimeVR"),
        (Page.Room, "Разметка"),
        (Page.Keyboard, "Клавиатура"),
        (Page.Input, "Ввод"),
        (Page.Quality, "Качество"),
        (Page.Appearance, "Оформление"),
    };

    readonly ActivePage _active = new();
    readonly AddPage _add = new();
    readonly LayoutsPage _layouts = new();
    readonly WatchSettingsPage _watch = new();
    readonly MonitorPage _monitor = new();
    readonly SlimePage _slime = new();
    readonly RoomPage _room = new();
    readonly KeyboardSettingsPage _keyboard = new();
    readonly InputPage _input = new();
    readonly QualityPage _quality = new();
    readonly AppearancePage _appearance = new();

    UiMetrics _m = UiMetrics.Desktop;
    UiFonts _fonts = null!;
    UiTheme _theme = UiTheme.Fallback;
    string _appliedTheme = "";
    int _appliedVersion = -1;
    Page _page = Page.Active;
    UiSurfaceKind _kind;
    int _scaleVersion = -1;

    public void Setup(UiSurfaceKind kind)
    {
        _kind = kind;
        _fonts = UiFonts.Load();
        var io = ImGui.GetIO();
        io.FontDefault = _fonts.Regular;
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        ApplyMetrics();
        ApplyTheme(AppState.Empty.ThemeId);

        // screenshots: DVRM_UI_PAGE=active|add|layouts|watch|monitor|slime|room|keyboard|input|quality|appearance
        if (Enum.TryParse<Page>(Environment.GetEnvironmentVariable("DVRM_UI_PAGE"), true, out var page)) _page = page;
    }

    // sizes follow the UI scale pref
    void ApplyMetrics()
    {
        _scaleVersion = UiPrefs.Version;
        _m = UiMetrics.For(_kind).Scaled(UiPrefs.Scale);
        var style = ImGui.GetStyle();
        style.FontSizeBase = _m.FontSize;
        style.FramePadding = _m.FramePadding;
        style.ItemSpacing = _m.ItemSpacing;
        style.ItemInnerSpacing = new Vector2(_m.Gap, _m.Gap);
        style.WindowPadding = new Vector2(0, 0);
        style.GrabMinSize = _m.GrabMinSize;
        style.ScrollbarSize = _m.ScrollbarSize;
        style.SelectableTextAlign = new Vector2(0, 0.5f);
        style.IndentSpacing = _m.Pad;
    }

    bool _envTheme;

    public void Draw(UiFrame f)
    {
        if (!_envTheme)
        {
            // screenshots: DVRM_UI_THEME=<id>
            _envTheme = true;
            var id = Environment.GetEnvironmentVariable("DVRM_UI_THEME");
            if (!string.IsNullOrEmpty(id)) f.Backend.SetTheme(id);
        }
        var state = f.Backend.State;
        if (UiPrefs.Version != _scaleVersion) ApplyMetrics();
        ApplyTheme(state.ThemeId);
        var c = new UiContext(f, _m, _fonts, _theme);

        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.Begin("##root", flags);

        DrawNav(c);
        ImGui.SameLine(0, 0);
        DrawContent(c);

        ImGui.End();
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

    void DrawNav(UiContext c)
    {
        var m = c.M;
        var h = c.Frame.Height;
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(m.Pad, m.Pad));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, c.T.Panel);
        ImGui.BeginChild("##nav", new Vector2(m.NavW, h), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoScrollbar);

        ImGui.PushFont(c.Fonts.Bold, m.FontSize * 1.1f);
        ImGui.TextUnformatted("DesktopVRMirror");
        ImGui.PopFont();
        Widgets.Small(c, c.IsDashboard ? "Дашборд" : "Настройки");
        Widgets.Space(c);

        var avail = ImGui.GetContentRegionAvail().X;
        var dl = ImGui.GetWindowDrawList();
        foreach (var (page, title) in Nav)
        {
            var selected = page == _page;
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.Selectable("##" + page, selected, ImGuiSelectableFlags.None, new Vector2(avail, m.RowH)))
                _page = page;
            var after = ImGui.GetCursorScreenPos();
            if (selected)
                dl.AddRectFilled(new Vector2(start.X, start.Y + m.Gap * 0.5f), new Vector2(start.X + 4, start.Y + m.RowH - m.Gap * 0.5f), Widgets.U32(c.T.Accent), 2f);
            ImGui.SetCursorScreenPos(new Vector2(start.X + m.Gap * 1.25f, start.Y + (m.RowH - m.FontSize) / 2f));
            if (selected) Widgets.Bold(c, title);
            else ImGui.TextUnformatted(title);
            Widgets.EndOverlap(after);
        }

        DrawNavFooter(c);

        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);

        // nav edge line
        var p0 = new Vector2(m.NavW - 1, 0);
        ImGui.GetWindowDrawList().AddRectFilled(p0, new Vector2(m.NavW, c.Frame.Height), Widgets.U32(c.T.PanelBorder));
    }

    void DrawNavFooter(UiContext c)
    {
        var m = c.M;
        var vr = c.State.Vr;
        var (text, color) = vr.Connection switch
        {
            VrConnection.Connected => ("SteamVR подключён", c.T.Good),
            VrConnection.Connecting => ("Подключение к SteamVR", c.T.Warn),
            _ => ("SteamVR не подключён", c.T.Bad),
        };
        var lineH = m.SmallSize + m.Gap;
        var y = ImGui.GetWindowHeight() - m.Pad - lineH;
        if (y < ImGui.GetCursorPosY()) return;
        ImGui.SetCursorPosY(y);
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var r = m.SmallSize * 0.3f;
        dl.AddCircleFilled(new Vector2(p.X + r, p.Y + m.SmallSize * 0.55f), r, Widgets.U32(color));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + r * 2 + m.Gap * 0.75f);
        ImGui.PushFont(c.Fonts.Regular, m.SmallSize);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.PopFont();
    }

    void DrawContent(UiContext c)
    {
        var m = c.M;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(m.Pad * 1.25f, m.Pad * 1.25f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, c.T.Bg);
        ImGui.BeginChild("##content", new Vector2(0, c.Frame.Height), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();

        DrawVrBanner(c);

        switch (_page)
        {
            case Page.Active: _active.Draw(c, () => _page = Page.Add, () => _page = Page.Watch); break;
            case Page.Add:
                _add.Draw(c, (kind, id) =>
                {
                    _active.Select(kind, id);
                    _page = Page.Active;
                });
                break;
            case Page.Watch: _watch.Draw(c); break;
            case Page.Monitor: _monitor.Draw(c); break;
            case Page.Slime: _slime.Draw(c); break;
            case Page.Room: _room.Draw(c); break;
            case Page.Keyboard: _keyboard.Draw(c); break;
            case Page.Input: _input.Draw(c); break;
            case Page.Quality: _quality.Draw(c); break;
            case Page.Layouts: _layouts.Draw(c); break;
            case Page.Appearance: _appearance.Draw(c); break;
        }

        ImGui.EndChild();
    }

    static void DrawVrBanner(UiContext c)
    {
        var vr = c.State.Vr;
        if (vr.Connection == VrConnection.Connected) return;
        if (vr.Connection == VrConnection.Connecting)
            Widgets.Banner(c, c.T.Warn, "Подключение к SteamVR...", "Оверлеи появятся, как только SteamVR ответит. Настройки можно менять уже сейчас.");
        else
            Widgets.Banner(c, c.T.Bad, "SteamVR не подключён",
                string.IsNullOrWhiteSpace(vr.Error)
                    ? "Запустите SteamVR. Настройки сохраняются и применятся после подключения."
                    : vr.Error);
        Widgets.Space(c, 0.5f);
    }
}
