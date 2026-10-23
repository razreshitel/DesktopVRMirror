namespace DesktopVRMirror.Tray;

static class AppIcon
{
    static Icon? _icon;

    // assets icon, system fallback
    public static Icon Get()
    {
        if (_icon != null) return _icon;
        var path = Path.Combine(Config.Paths.AppDir, "assets", "icons", "app.ico");
        try { _icon = File.Exists(path) ? new Icon(path) : SystemIcons.Application; }
        catch { _icon = SystemIcons.Application; }
        return _icon;
    }
}
