using System.Diagnostics;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Tray;

sealed class TrayIcon : ApplicationContext
{
    readonly App _app;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _status;
    readonly System.Windows.Forms.Timer _timer;
    readonly SettingsWindow _window;

    public TrayIcon(App app)
    {
        _app = app;
        _window = new SettingsWindow();
        _app.AttachWindow(_window);
        _app.SettingsRequested += () => _window.BeginInvoke(ShowSettings);

        _status = new ToolStripMenuItem("Starting...") { Enabled = false };
        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings", null, (_, _) => ShowSettings());
        menu.Items.Add("Open log", null, (_, _) => Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }));
        menu.Items.Add("Register in SteamVR (autostart)", null, (_, _) => _app.RegisterManifest(Notify));
        menu.Items.Add("Unregister from SteamVR", null, (_, _) => _app.UnregisterManifest(Notify));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => _app.Stop());

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "DesktopVRMirror",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowSettings();

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        _app.Exited += () => _window.BeginInvoke(ExitThread);
    }

    void ShowSettings()
    {
        _window.Show();
        if (_window.WindowState == FormWindowState.Minimized) _window.WindowState = FormWindowState.Normal;
        _window.Activate();
    }

    void Refresh()
    {
        var s = _app.State;
        _status.Text = s.Vr.Connection switch
        {
            VrConnection.Connected => $"SteamVR connected, {s.Overlays.Count} overlay(s)",
            VrConnection.Connecting => $"Waiting for SteamVR ({s.Vr.Error})",
            _ => "SteamVR disconnected",
        };
    }

    void Notify(string result) =>
        _window.BeginInvoke(() => _icon.ShowBalloonTip(3000, "DesktopVRMirror", result, ToolTipIcon.Info));

    protected override void ExitThreadCore()
    {
        _timer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _window.Dispose();
        base.ExitThreadCore();
    }
}
