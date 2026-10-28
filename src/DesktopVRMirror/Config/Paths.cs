namespace DesktopVRMirror.Config;

static class Paths
{
    public static string AppDir => AppContext.BaseDirectory;
    // exe and user files
    public static string RootDir
    {
        get
        {
            var app = AppDir.TrimEnd('\\', '/');
            return Path.GetFileName(app).Equals("app", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(app)! : app;
        }
    }
    public static string RoamingDir => Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopVRMirror"));
    public static string LocalDir => Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopVRMirror"));
    public static string LogDir => Ensure(Path.Combine(LocalDir, "logs"));
    public static string ModelsDir => Ensure(Path.Combine(LocalDir, "models"));
    public static string SettingsFile => Path.Combine(RoamingDir, "settings.json");
    public static string UserKeyboardFormatsDir => Ensure(Path.Combine(RoamingDir, "keyboard", "formats"));
    public static string ManifestFile => Path.Combine(RootDir, "desktopvrmirror.vrmanifest");

    static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
