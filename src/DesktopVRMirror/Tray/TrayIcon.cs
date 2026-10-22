using System.Diagnostics;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Tray;

sealed class TrayIcon : ApplicationContext
{
    readonly App _app;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _status;
    readonly System.Windows.Forms.Timer _timer;

    public TrayIcon(App app)
    {
        _app = app;
        _status = new ToolStripMenuItem("Starting...") { Enabled = false };
        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(new ToolStripSeparator());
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

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        _app.Exited += () => _icon.ContextMenuStrip.BeginInvoke(ExitThread);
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
        _icon.ContextMenuStrip!.BeginInvoke(() => _icon.ShowBalloonTip(3000, "DesktopVRMirror", result, ToolTipIcon.Info));

    protected override void ExitThreadCore()
    {
        _timer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
