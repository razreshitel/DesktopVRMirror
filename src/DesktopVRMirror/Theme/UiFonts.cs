using Hexa.NET.ImGui;

namespace DesktopVRMirror.Theme;

// Segoe UI + symbol fallbacks
public sealed class UiFonts
{
    const string RegularPath = @"C:\Windows\Fonts\segoeui.ttf";
    const string BoldPath = @"C:\Windows\Fonts\segoeuib.ttf";

    // merged in this order
    static readonly string[] FallbackPaths =
    {
        @"C:\Windows\Fonts\seguisym.ttf",
        @"C:\Windows\Fonts\seguiemj.ttf",
    };

    // Segoe Fluent Icons, then MDL2 (same code points)
    static readonly string[] IconPaths =
    {
        @"C:\Windows\Fonts\SegoeIcons.ttf",
        @"C:\Windows\Fonts\segmdl2.ttf",
    };

    public ImFontPtr Regular { get; private set; }
    public ImFontPtr Bold { get; private set; }
    // separate glyph font, not merged
    public ImFontPtr Icons { get; private set; }
    public bool IsSystemFont { get; private set; }
    public int MergedCount { get; private set; }

    public unsafe bool HasIcons => Icons.Handle != null;

    // call with context current
    public static unsafe UiFonts Load()
    {
        var fonts = ImGui.GetIO().Fonts;
        var r = new UiFonts();
        var regular = TryAdd(fonts, RegularPath, false);
        if (regular.Handle == null)
        {
            Log.Warn("Segoe UI not found, using ImGui default font");
            regular = fonts.AddFontDefault();
            r.Regular = regular;
            r.Bold = regular;
            r.IsSystemFont = false;
            r.Icons = LoadIcons(fonts);
            return r;
        }
        r.MergedCount = MergeFallbacks(fonts);
        var bold = TryAdd(fonts, BoldPath, false);
        if (bold.Handle != null) MergeFallbacks(fonts);
        r.Regular = regular;
        r.Bold = bold.Handle == null ? regular : bold;
        r.IsSystemFont = true;
        r.Icons = LoadIcons(fonts);
        return r;
    }

    static unsafe ImFontPtr LoadIcons(ImFontAtlasPtr fonts)
    {
        foreach (var path in IconPaths)
        {
            var f = TryAdd(fonts, path, false);
            if (f.Handle != null) return f;
        }
        Log.Warn("Icon font not found, using drawn icons");
        return default;
    }

    // into the last added font
    static unsafe int MergeFallbacks(ImFontAtlasPtr fonts)
    {
        var n = 0;
        foreach (var path in FallbackPaths)
            if (TryAdd(fonts, path, true).Handle != null) n++;
        return n;
    }

    static unsafe ImFontPtr TryAdd(ImFontAtlasPtr fonts, string path, bool merge)
    {
        try
        {
            if (!File.Exists(path))
            {
                if (merge) Log.Warn($"Fallback font missing: {path}");
                return default;
            }
            if (!merge) return fonts.AddFontFromFileTTF(path);
            // native defaults, then merge flag
            var cfg = ImGui.ImFontConfig();
            try
            {
                cfg.MergeMode = true;
                return fonts.AddFontFromFileTTF(path, cfg.Handle);
            }
            finally
            {
                ImGui.Destroy(cfg);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Font {path}: {ex.Message}");
            return default;
        }
    }
}
