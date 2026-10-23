using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// head-locked toast stack, newest at the bottom
public sealed class ToastUi : IUiFrontend
{
    const float FadeSeconds = 1.5f;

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
        style.FontSizeBase = 26f;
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

    static uint U32(Vector4 c) => ImGuiTheme.U32(c);

    public void Draw(UiFrame f)
    {
        var s = f.Backend.State;
        ApplyTheme(s.ThemeId);
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(f.Width, f.Height));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoNavFocus;
        ImGui.Begin("##toasts", flags);

        var scale = f.Width / 900f;
        var margin = 12f * scale;
        var gap = 10f * scale;
        var cardH = 104f * scale;
        var now = DateTime.Now;
        var toasts = s.Toasts.OrderBy(t => t.Id).ToList();
        var maxCards = Math.Max(1, (int)((f.Height - margin * 2 + gap) / (cardH + gap)));
        if (toasts.Count > maxCards) toasts = toasts.Skip(toasts.Count - maxCards).ToList();

        var y = f.Height - margin - cardH;
        for (var i = toasts.Count - 1; i >= 0; i--)
        {
            var t = toasts[i];
            var left = (float)(t.ExpiresAt - now).TotalSeconds;
            var alpha = Math.Clamp(left / FadeSeconds, 0f, 1f);
            if (alpha <= 0f) continue;
            DrawCard(f, t, new Vector2(margin, y), new Vector2(f.Width - margin * 2, cardH), alpha, scale);
            y -= cardH + gap;
        }

        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(new Vector2(f.Width, f.Height));
        ImGui.End();
    }

    Vector4 LevelColor(ToastLevel level) => level switch
    {
        ToastLevel.Bad => _theme.Bad,
        ToastLevel.Warn => _theme.Warn,
        _ => _theme.Accent,
    };

    void DrawCard(UiFrame f, Toast t, Vector2 pos, Vector2 size, float alpha, float scale)
    {
        var dl = ImGui.GetWindowDrawList();
        var r = 14f * scale;
        var col = LevelColor(t.Level);
        var bg = UiTheme.WithAlpha(_theme.ToastBg, _theme.ToastBg.W * alpha);
        dl.AddRectFilled(pos, pos + size, U32(bg), r);
        dl.AddRect(pos, pos + size, U32(UiTheme.WithAlpha(_theme.PanelBorder, alpha)), r);
        // level strip
        dl.AddRectFilled(pos, new Vector2(pos.X + 8f * scale, pos.Y + size.Y), U32(UiTheme.WithAlpha(col, alpha)), r, ImDrawFlags.RoundCornersLeft);

        var iconR = 22f * scale;
        var iconC = new Vector2(pos.X + 24f * scale + iconR, pos.Y + size.Y / 2f);
        var picture = Gfx.UiImages.Ref(t.Image);
        if (picture.HasValue)
        {
            // sender picture instead of the level icon
            var pr = iconR * 1.15f;
            var pmin = iconC - new Vector2(pr, pr);
            var pmax = iconC + new Vector2(pr, pr);
            dl.AddImageRounded(picture.Value, pmin, pmax, Vector2.Zero, Vector2.One, U32(new Vector4(1, 1, 1, alpha)), pr * 0.3f);
            dl.AddRect(pmin, pmax, U32(UiTheme.WithAlpha(_theme.PanelBorder, alpha)), pr * 0.3f);
        }
        else DrawIcon(dl, t, iconC, iconR, UiTheme.WithAlpha(col, alpha), UiTheme.WithAlpha(_theme.AccentText, alpha));

        var textX = iconC.X + iconR + 18f * scale;
        var maxW = pos.X + size.X - textX - 16f * scale;
        var titleSize = 30f * scale;
        var textSize = 24f * scale;
        ImGui.PushFont(_fonts.Bold, titleSize);
        var title = Ellipsis(t.Title, maxW);
        dl.AddText(new Vector2(textX, pos.Y + 16f * scale), U32(UiTheme.WithAlpha(_theme.Text, alpha)), title);
        ImGui.PopFont();
        ImGui.PushFont(_fonts.Regular, textSize);
        var text = Ellipsis(t.Text, maxW);
        dl.AddText(new Vector2(textX, pos.Y + 16f * scale + titleSize + 6f * scale), U32(UiTheme.WithAlpha(_theme.TextMuted, alpha)), text);
        ImGui.PopFont();

        // click dismisses
        ImGui.SetCursorScreenPos(pos);
        ImGui.PushID((int)t.Id);
        if (ImGui.InvisibleButton("##toast", size)) f.Backend.DismissToast(t.Id);
        ImGui.PopID();
    }

    static string Ellipsis(string s, float maxW)
    {
        if (ImGui.CalcTextSize(s).X <= maxW) return s;
        var n = s.Length;
        while (n > 1 && ImGui.CalcTextSize(s[..n] + "...").X > maxW) n--;
        return s[..n].TrimEnd() + "...";
    }

    void DrawIcon(ImDrawListPtr dl, Toast t, Vector2 c, float r, Vector4 col, Vector4 fg)
    {
        dl.AddCircleFilled(c, r, U32(col));
        var th = MathF.Max(2f, r * 0.14f);
        // Segoe Fluent glyphs when the icon font loaded
        var fluent = t.Icon switch
        {
            "battery" => "",
            "fps" => null,
            "info" => "",
            _ => t.Level == ToastLevel.Info ? "" : "",
        };
        if (fluent != null && _fonts.HasIcons)
        {
            ImGui.PushFont(_fonts.Icons, r * 1.1f);
            var fm = ImGui.CalcTextSize(fluent);
            dl.AddText(c - fm / 2f, U32(fg), fluent);
            ImGui.PopFont();
            return;
        }
        switch (t.Icon)
        {
            case "battery":
                var bw = r * 1.1f;
                var bh = r * 0.6f;
                var bmin = new Vector2(c.X - bw / 2f, c.Y - bh / 2f);
                var bmax = new Vector2(c.X + bw / 2f, c.Y + bh / 2f);
                dl.AddRect(bmin, bmax, U32(fg), r * 0.1f, ImDrawFlags.None, th);
                dl.AddRectFilled(new Vector2(bmax.X, c.Y - bh * 0.25f), new Vector2(bmax.X + r * 0.12f, c.Y + bh * 0.25f), U32(fg));
                dl.AddRectFilled(bmin + new Vector2(th, th), new Vector2(bmin.X + th + (bw - th * 2) * 0.25f, bmax.Y - th), U32(fg));
                break;
            case "fps":
                ImGui.PushFont(_fonts.Bold, r * 0.9f);
                var m = ImGui.CalcTextSize("FPS");
                dl.AddText(c - m / 2f, U32(fg), "FPS");
                ImGui.PopFont();
                break;
            default:
                var glyph = t.Level == ToastLevel.Info ? "i" : "!";
                ImGui.PushFont(_fonts.Bold, r * 1.4f);
                var g = ImGui.CalcTextSize(glyph);
                dl.AddText(c - g / 2f, U32(fg), glyph);
                ImGui.PopFont();
                break;
        }
    }
}
