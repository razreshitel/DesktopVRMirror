using DesktopVRMirror.Config;
using Valve.VR;

namespace DesktopVRMirror.Vr;

static class Manifest
{
    public const string AppKey = "razreshitel.desktopvrmirror";

    public static bool IsRegistered => OpenVR.Applications.IsApplicationInstalled(AppKey);
    public static bool AutoLaunch => OpenVR.Applications.GetApplicationAutoLaunch(AppKey);

    // tie this process to the manifest
    public static void Identify()
    {
        var err = OpenVR.Applications.IdentifyApplication((uint)Environment.ProcessId, AppKey);
        if (err != EVRApplicationError.None) Log.Warn($"IdentifyApplication: {err}");
        var sb = new System.Text.StringBuilder(1024);
        var e = EVRApplicationError.None;
        OpenVR.Applications.GetApplicationPropertyString(AppKey, EVRApplicationProperty.ImagePath_String, sb, 1024, ref e);
        Log.Info($"SteamVR image path: {sb} ({e})");
    }

    // cached paths point nowhere
    public static bool Stale()
    {
        var sb = new System.Text.StringBuilder(1024);
        var e = EVRApplicationError.None;
        OpenVR.Applications.GetApplicationPropertyString(AppKey, EVRApplicationProperty.ImagePath_String, sb, 1024, ref e);
        if (e != EVRApplicationError.None) return false;
        var p = sb.ToString();
        if (p.StartsWith("file:///")) p = Uri.UnescapeDataString(p[8..]);
        return !File.Exists(p);
    }

    public static string Register()
    {
        var err = OpenVR.Applications.AddApplicationManifest(Paths.ManifestFile, false);
        if (err != EVRApplicationError.None) return $"AddApplicationManifest: {err}";
        err = OpenVR.Applications.SetApplicationAutoLaunch(AppKey, true);
        if (err != EVRApplicationError.None) return $"SetApplicationAutoLaunch: {err}";
        Log.Info($"Manifest registered: {Paths.ManifestFile}");
        return "ok";
    }

    public static string Unregister()
    {
        var err = OpenVR.Applications.RemoveApplicationManifest(Paths.ManifestFile);
        Log.Info($"Manifest removed: {err}");
        return err == EVRApplicationError.None ? "ok" : err.ToString();
    }
}
