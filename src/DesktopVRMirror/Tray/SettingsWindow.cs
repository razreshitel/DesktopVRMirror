using DesktopVRMirror.Gfx;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Tray;

// desktop host for the ImGui settings UI
sealed class SettingsWindow : Form
{
    public volatile bool IsShown;
    public volatile int ClientW, ClientH;
    public IntPtr Hwnd { get; private set; }
    public Action<UiInput>? Input;

    public SettingsWindow()
    {
        Text = "DesktopVRMirror";
        Icon = AppIcon.Get();
        ClientSize = new Size(1100, 720);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        KeyPreview = true;
        Hwnd = Handle;
        ClientW = ClientSize.Width;
        ClientH = ClientSize.Height;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClientW = ClientSize.Width;
        ClientH = ClientSize.Height;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        IsShown = Visible && WindowState != FormWindowState.Minimized;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        IsShown = Visible && WindowState != FormWindowState.Minimized;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void OnMouseMove(MouseEventArgs e) => Input?.Invoke(new UiMouseMove(e.X, e.Y));
    protected override void OnMouseLeave(EventArgs e) => Input?.Invoke(new UiMouseLeave());
    protected override void OnMouseDown(MouseEventArgs e) => Button(e, true);
    protected override void OnMouseUp(MouseEventArgs e) => Button(e, false);
    protected override void OnMouseWheel(MouseEventArgs e) => Input?.Invoke(new UiWheel(0, e.Delta / 120f));
    protected override void OnGotFocus(EventArgs e) => Input?.Invoke(new UiFocus(true));
    protected override void OnLostFocus(EventArgs e) => Input?.Invoke(new UiFocus(false));

    void Button(MouseEventArgs e, bool down)
    {
        if (down) Capture = true;
        var b = e.Button switch { MouseButtons.Left => 0, MouseButtons.Right => 1, MouseButtons.Middle => 2, _ => -1 };
        if (b >= 0) Input?.Invoke(new UiMouseButton(b, down));
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (!char.IsControl(e.KeyChar)) Input?.Invoke(new UiChar(e.KeyChar));
    }

    protected override void OnKeyDown(KeyEventArgs e) => Key(e, true);
    protected override void OnKeyUp(KeyEventArgs e) => Key(e, false);

    void Key(KeyEventArgs e, bool down)
    {
        Input?.Invoke(new UiKey(ImGuiKey.ModCtrl, e.Control));
        Input?.Invoke(new UiKey(ImGuiKey.ModShift, e.Shift));
        Input?.Invoke(new UiKey(ImGuiKey.ModAlt, e.Alt));
        var k = Map(e.KeyCode);
        if (k != ImGuiKey.None) Input?.Invoke(new UiKey(k, down));
    }

    protected override bool IsInputKey(Keys keyData) => true;

    static ImGuiKey Map(Keys k) => k switch
    {
        Keys.Tab => ImGuiKey.Tab,
        Keys.Left => ImGuiKey.LeftArrow,
        Keys.Right => ImGuiKey.RightArrow,
        Keys.Up => ImGuiKey.UpArrow,
        Keys.Down => ImGuiKey.DownArrow,
        Keys.PageUp => ImGuiKey.PageUp,
        Keys.PageDown => ImGuiKey.PageDown,
        Keys.Home => ImGuiKey.Home,
        Keys.End => ImGuiKey.End,
        Keys.Insert => ImGuiKey.Insert,
        Keys.Delete => ImGuiKey.Delete,
        Keys.Back => ImGuiKey.Backspace,
        Keys.Space => ImGuiKey.Space,
        Keys.Enter => ImGuiKey.Enter,
        Keys.Escape => ImGuiKey.Escape,
        Keys.A => ImGuiKey.A,
        Keys.C => ImGuiKey.C,
        Keys.V => ImGuiKey.V,
        Keys.X => ImGuiKey.X,
        Keys.Y => ImGuiKey.Y,
        Keys.Z => ImGuiKey.Z,
        _ => ImGuiKey.None,
    };
}
