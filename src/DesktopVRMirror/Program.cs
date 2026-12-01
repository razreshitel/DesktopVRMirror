using DesktopVRMirror.Tray;

namespace DesktopVRMirror;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Log.Error("Fatal", ex);
            return 2;
        }
    }

    static int Run(string[] args)
    {
        // before any mode, helper included
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        if (args.Contains("--probe-capture"))
        {
            File.WriteAllText(Path.Combine(Config.Paths.LogDir, "probe-capture.txt"), Vr.DeviceProbe.CaptureAlpha());
            return 0;
        }

        var vrs = Array.IndexOf(args, "--vr-setting");
        if (vrs >= 0 && args.Length > vrs + 2)
        {
            File.WriteAllText(Path.Combine(Config.Paths.LogDir, "vr-setting.txt"), Vr.FadeProbe.Setting(args[vrs + 1], args[vrs + 2], args.Length > vrs + 3 ? args[vrs + 3] : null));
            return 0;
        }

        var fade = Array.IndexOf(args, "--probe-fade");
        if (fade >= 0)
        {
            var variants = args.Length > fade + 1 ? args[fade + 1].Split(',') : new[] { "raw", "bgra", "rgba", "ignorealpha" };
            File.WriteAllText(Path.Combine(Config.Paths.LogDir, "probe-fade.txt"), Vr.FadeProbe.Run(variants));
            return 0;
        }

        if (args.Contains("--probe"))
        {
            var outFile = Path.Combine(Config.Paths.LogDir, "probe.txt");
            File.WriteAllText(outFile, Vr.DeviceProbe.Run());
            return 0;
        }

        if (args.Contains("--slime-probe"))
        {
            Log.Init("slimeprobe");
            return Slime.SlimeProbe.Run(Path.Combine(Config.Paths.LogDir, "slime-probe.txt"));
        }

        var helper = Array.IndexOf(args, "--elevated-helper");
        if (helper >= 0 && helper + 2 < args.Length)
        {
            Log.Init("elevated");
            return Input.ElevatedBridge.RunHelper(args[helper + 1], int.Parse(args[helper + 2]));
        }

        if (args.Contains("--adb-probe"))
        {
            Log.Init("adbprobe");
            return Monitor.AdbBattery.Probe(Path.Combine(Config.Paths.LogDir, "adb-probe.txt"));
        }

        if (args.Contains("--selftest"))
            return SelfTest.Run(Path.Combine(Config.Paths.LogDir, "selftest.txt"));

        var voice = Array.IndexOf(args, "--voice-test");
        if (voice >= 0 && voice + 1 < args.Length)
        {
            // --voice-test in.wav [ru|en]
            Log.Init("voicetest");
            return Voice.VoiceTest.Run(args[voice + 1], Path.Combine(Config.Paths.LogDir, "voicetest.txt"), voice + 2 < args.Length ? args[voice + 2] : null);
        }

        var room = Array.IndexOf(args, "--room-test");
        if (room >= 0 && room + 1 < args.Length) return Vr.RoomTest.Run(args[room + 1]);

        if (args.Contains("--ui-preview"))
        {
            Log.Init("preview");
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            return UiPreview.Window();
        }

        var shot = Array.IndexOf(args, "--ui-shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            // --ui-shot out.png [dashboard|desktop|watch|keyboard] [w] [h]
            Log.Init("preview");
            var kind = (args.Length > shot + 2 ? args[shot + 2] : "") switch
            {
                "dashboard" => Contracts.UiSurfaceKind.Dashboard,
                "watch" => Contracts.UiSurfaceKind.Watch,
                "keyboard" => Contracts.UiSurfaceKind.Keyboard,
                "toast" => Contracts.UiSurfaceKind.Toast,
                _ => Contracts.UiSurfaceKind.Desktop,
            };
            var w = args.Length > shot + 3 ? int.Parse(args[shot + 3]) : 1100;
            var h = args.Length > shot + 4 ? int.Parse(args[shot + 4]) : 720;
            return UiPreview.Shot(args[shot + 1], kind, w, h, 4);
        }

        using var mutex = new Mutex(true, "DesktopVRMirror.Single", out var first);
        if (!first) return 1;

        Log.Init();
        Log.Info($"Start {string.Join(' ', args)}");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.ThreadException += (_, e) => Log.Error("UI thread", e.Exception);

        using var app = new App();
        var tray = new TrayIcon(app);
        app.Start();
        if (args.Contains("--show-settings")) app.Actions.Invoke(Contracts.ActionIds.OpenSettings);
        if (args.Contains("--dev-uvprobe")) app.DevUvProbe();
        var dev = Array.IndexOf(args, "--dev-window");
        if (dev >= 0 && dev + 1 < args.Length)
            app.DevAttachWindow(args[dev + 1], args.Length > dev + 2 && args[dev + 2] == "right");
        Application.Run(tray);
        Log.Info("Exit");
        return 0;
    }
}
