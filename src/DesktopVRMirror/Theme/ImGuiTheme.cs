using System.Numerics;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Theme;

// tokens -> ImGui style
public static class ImGuiTheme
{
    public static void Apply(UiTheme t, ImGuiStylePtr style)
    {
        var panel = UiTheme.WithAlpha(t.Panel, t.PanelAlpha);
        var frame = UiTheme.Mix(t.Panel, t.Bg, 0.6f);
        var button = UiTheme.Mix(t.Panel, t.Text, 0.08f);
        var header = UiTheme.Mix(t.Panel, t.Accent, 0.28f);

        Set(style, ImGuiCol.Text, t.Text);
        Set(style, ImGuiCol.TextDisabled, t.TextMuted);
        Set(style, ImGuiCol.TextLink, t.Accent);
        Set(style, ImGuiCol.WindowBg, t.Bg);
        Set(style, ImGuiCol.ChildBg, panel);
        Set(style, ImGuiCol.PopupBg, panel);
        Set(style, ImGuiCol.Border, t.PanelBorder);
        Set(style, ImGuiCol.BorderShadow, UiTheme.WithAlpha(t.Bg, 0f));
        Set(style, ImGuiCol.FrameBg, frame);
        Set(style, ImGuiCol.FrameBgHovered, UiTheme.Mix(frame, t.Accent, 0.18f));
        Set(style, ImGuiCol.FrameBgActive, UiTheme.Mix(frame, t.Accent, 0.32f));
        Set(style, ImGuiCol.TitleBg, t.Bg);
        Set(style, ImGuiCol.TitleBgActive, t.Bg);
        Set(style, ImGuiCol.TitleBgCollapsed, t.Bg);
        Set(style, ImGuiCol.MenuBarBg, t.Panel);
        Set(style, ImGuiCol.ScrollbarBg, UiTheme.WithAlpha(t.Bg, 0f));
        Set(style, ImGuiCol.ScrollbarGrab, t.PanelBorder);
        Set(style, ImGuiCol.ScrollbarGrabHovered, UiTheme.Mix(t.PanelBorder, t.Text, 0.25f));
        Set(style, ImGuiCol.ScrollbarGrabActive, t.Accent);
        Set(style, ImGuiCol.CheckMark, t.Accent);
        Set(style, ImGuiCol.SliderGrab, t.Accent);
        Set(style, ImGuiCol.SliderGrabActive, UiTheme.Mix(t.Accent, t.AccentText, 0.25f));
        Set(style, ImGuiCol.Button, button);
        Set(style, ImGuiCol.ButtonHovered, UiTheme.Mix(t.Panel, t.Text, 0.16f));
        Set(style, ImGuiCol.ButtonActive, t.Accent);
        Set(style, ImGuiCol.Header, header);
        Set(style, ImGuiCol.HeaderHovered, UiTheme.Mix(t.Panel, t.Accent, 0.4f));
        Set(style, ImGuiCol.HeaderActive, t.Accent);
        Set(style, ImGuiCol.Separator, t.PanelBorder);
        Set(style, ImGuiCol.SeparatorHovered, t.Accent);
        Set(style, ImGuiCol.SeparatorActive, t.Accent);
        Set(style, ImGuiCol.ResizeGrip, UiTheme.WithAlpha(t.PanelBorder, 0.5f));
        Set(style, ImGuiCol.ResizeGripHovered, t.Accent);
        Set(style, ImGuiCol.ResizeGripActive, t.Accent);
        Set(style, ImGuiCol.Tab, t.Panel);
        Set(style, ImGuiCol.TabHovered, UiTheme.Mix(t.Panel, t.Accent, 0.4f));
        Set(style, ImGuiCol.TabSelected, header);
        Set(style, ImGuiCol.TabSelectedOverline, t.Accent);
        Set(style, ImGuiCol.TabDimmed, t.Panel);
        Set(style, ImGuiCol.TabDimmedSelected, header);
        Set(style, ImGuiCol.TabDimmedSelectedOverline, UiTheme.WithAlpha(t.Accent, 0.5f));
        Set(style, ImGuiCol.PlotLines, t.Accent);
        Set(style, ImGuiCol.PlotLinesHovered, t.Warn);
        Set(style, ImGuiCol.PlotHistogram, t.Accent);
        Set(style, ImGuiCol.PlotHistogramHovered, t.Warn);
        Set(style, ImGuiCol.TableHeaderBg, UiTheme.Mix(t.Panel, t.Bg, 0.5f));
        Set(style, ImGuiCol.TableBorderStrong, t.PanelBorder);
        Set(style, ImGuiCol.TableBorderLight, UiTheme.Mix(t.PanelBorder, t.Panel, 0.5f));
        Set(style, ImGuiCol.TableRowBg, UiTheme.WithAlpha(t.Bg, 0f));
        Set(style, ImGuiCol.TableRowBgAlt, UiTheme.WithAlpha(t.Text, 0.03f));
        Set(style, ImGuiCol.TextSelectedBg, UiTheme.WithAlpha(t.Accent, 0.35f));
        Set(style, ImGuiCol.InputTextCursor, t.Text);
        Set(style, ImGuiCol.DragDropTarget, t.Accent);
        Set(style, ImGuiCol.NavCursor, t.Accent);
        Set(style, ImGuiCol.NavWindowingHighlight, t.Accent);
        Set(style, ImGuiCol.NavWindowingDimBg, UiTheme.WithAlpha(t.Bg, 0.6f));
        Set(style, ImGuiCol.ModalWindowDimBg, UiTheme.WithAlpha(t.Bg, 0.6f));

        style.WindowRounding = 0f;
        style.ChildRounding = t.Rounding;
        style.PopupRounding = t.Rounding;
        style.FrameRounding = MathF.Round(t.Rounding * 0.75f);
        style.GrabRounding = MathF.Round(t.Rounding * 0.75f);
        style.ScrollbarRounding = t.Rounding;
        style.TabRounding = MathF.Round(t.Rounding * 0.75f);
        style.WindowBorderSize = 0f;
        style.ChildBorderSize = t.BorderWidth;
        style.PopupBorderSize = 1f;
        // outlined buttons for thick-border themes
        style.FrameBorderSize = t.BorderWidth >= 2f ? 1f : 0f;
    }

    static unsafe void Set(ImGuiStylePtr style, ImGuiCol col, Vector4 v) => style.Handle->Colors[(int)col] = v;

    public static uint U32(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);
}
