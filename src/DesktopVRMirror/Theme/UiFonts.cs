using Hexa.NET.ImGui;

namespace DesktopVRMirror.Theme;

// Segoe UI with fallback
public sealed class UiFonts
{
    const string RegularPath = @"C:\Windows\Fonts\segoeui.ttf";
    const string BoldPath = @"C:\Windows\Fonts\segoeuib.ttf";

    public ImFontPtr Regular { get; private set; }
    public ImFontPtr Bold { get; private set; }
    public bool IsSystemFont { get; private set; }

    // call with context current
    public static unsafe UiFonts Load()
    {
        var fonts = ImGui.GetIO().Fonts;
        var r = new UiFonts();
        var regular = TryAdd(fonts, RegularPath);
        if (regular.Handle == null)
        {
            Log.Warn("Segoe UI not found, using ImGui default font");
            regular = fonts.AddFontDefault();
            r.Regular = regular;
            r.Bold = regular;
            r.IsSystemFont = false;
            return r;
        }
        var bold = TryAdd(fonts, BoldPath);
        r.Regular = regular;
        r.Bold = bold.Handle == null ? regular : bold;
        r.IsSystemFont = true;
        return r;
    }

    static unsafe ImFontPtr TryAdd(ImFontAtlasPtr fonts, string path)
    {
        try
        {
            if (!File.Exists(path)) return default;
            return fonts.AddFontFromFileTTF(path);
        }
        catch (Exception ex)
        {
            Log.Warn($"Font {path}: {ex.Message}");
            return default;
        }
    }
}
