using DesktopVRMirror.Tray;

namespace DesktopVRMirror;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--probe"))
        {
            var outFile = Path.Combine(Config.Paths.LogDir, "probe.txt");
            File.WriteAllText(outFile, Vr.DeviceProbe.Run());
            return 0;
        }

        using var mutex = new Mutex(true, "DesktopVRMirror.Single", out var first);
        if (!first) return 1;

        Log.Init();
        Log.Info($"Start {string.Join(' ', args)}");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.ThreadException += (_, e) => Log.Error("UI thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);

        using var app = new App();
        var tray = new TrayIcon(app);
        app.Start();
        Application.Run(tray);
        Log.Info("Exit");
        return 0;
    }
}
