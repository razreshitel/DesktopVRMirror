using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using DesktopVRMirror.Input;
using Valve.VR;
using Vortice.Direct3D11;

namespace DesktopVRMirror.Vr;

// wrist watch: ImGui surface on a controller
sealed class WatchOverlay : IMovable, IDisposable
{
    public const int CellPx = 128;
    const float FadeSeconds = 0.15f;

    readonly D3DDevice _dev;
    readonly Overlay _overlay;
    readonly ImGuiSurface _surface;
    readonly OverlayTexture _tex;
    ID3D11RenderTargetView? _rtv;
    WatchSettings _s = WatchSettings.Default;
    bool _shown, _buttonVisible;
    float _fade;
    long _lastRender;
    uint _appliedDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
    bool _dirty = true;
    int _page, _cols = 1, _rows = 1;

    public Action<AnchorKind>? Haptic;

    public WatchOverlay(D3DDevice dev, IUiFrontend ui)
    {
        _dev = dev;
        _overlay = new Overlay("dvrm.watch", "DesktopVRMirror watch");
        // below every window
        _overlay.SortOrder = OverlayManager.WatchSortOrder;
        _tex = new OverlayTexture(dev);
        _surface = new ImGuiSurface(dev, ui, UiSurfaceKind.Watch);
    }

    public string Id => "watch";
    public ulong Handle => _overlay.Handle;
    public bool AcceptsLaser => _shown && _s.Enabled && _s.Clickable && _fade > 0.5f;
    public bool AlwaysActive => true;
    public bool Pokeable => _s.TouchPress;
    public AnchorKind Anchor => _s.Hand;
    public float AspectHW => _rows / (float)_cols;
    public bool Visible => _shown;
    public bool Hovered { get; set; }

    public void Configure(WatchSettings s, int page)
    {
        if (s == _s && page == _page) return;
        _s = s;
        _page = page;
        // size to used cells only
        var widgets = page < s.Pages.Count ? s.Pages[page].Widgets : Array.Empty<WatchWidget>();
        _cols = Math.Max(1, widgets.Count > 0 ? widgets.Max(w => w.X + w.W) : s.Cols);
        _rows = Math.Max(1, widgets.Count > 0 ? widgets.Max(w => w.Y + w.H) : s.Rows);
        _dirty = true;
    }

    public void ToggleButtonVisibility() => _buttonVisible = !_buttonVisible;

    Matrix4x4 BaseT => _s.Side == WatchSide.Back
        ? VrMath.Pose(new Vector3(0f, 0.035f, 0.11f), new Vector3(-70f, 0f, 0f))
        : VrMath.Pose(new Vector3(0f, -0.03f, 0.11f), new Vector3(70f, 180f, 0f));

    // relative to raw controller pose
    Matrix4x4 Placement()
    {
        var t = VrMath.Pose(_s.Offset, _s.RotationDeg) * BaseT;
        return _s.Hand == AnchorKind.RightHand ? VrMath.MirrorX(t) : t;
    }

    internal static Vector3 GridTopLeft(WatchSettings s)
    {
        var cell = s.WidthMeters / Math.Max(1, s.Cols);
        return new Vector3(-s.WidthMeters / 2f, cell * s.Rows / 2f, 0);
    }

    // used cells keep the grid top-left
    Matrix4x4 Shown()
    {
        var cell = _s.WidthMeters / Math.Max(1, _s.Cols);
        var tl = GridTopLeft(_s);
        return Matrix4x4.CreateTranslation(tl.X + cell * _cols / 2f, tl.Y - cell * _rows / 2f, 0) * Placement();
    }

    // grid size change grows right and down
    public static WatchSettings KeepTopLeft(WatchSettings old, WatchSettings next)
    {
        var d = GridTopLeft(old) - GridTopLeft(next);
        if (next.Hand == AnchorKind.RightHand) d.X = -d.X;
        var r = Matrix4x4.CreateFromQuaternion(VrMath.FromEulerDeg(next.RotationDeg));
        return next with { Offset = next.Offset + Vector3.TransformNormal(d, r) };
    }

    public float ShownHeight => _s.WidthMeters / Math.Max(1, _s.Cols) * _rows;
    public bool Grabbable => AcceptsLaser && !_s.Locked;
    public WatchSettings Settings => _s;

    public bool TryWorld(Devices devices, out Matrix4x4 world)
    {
        world = Matrix4x4.Identity;
        if (!devices.TryPose(devices.IndexFor(_s.Hand), out var ctrl)) return false;
        world = Shown() * ctrl;
        return true;
    }

    // world pose back to offset + rotation
    public WatchSettings FromWorld(Matrix4x4 world, Devices devices, float width)
    {
        if (!devices.TryPose(devices.IndexFor(_s.Hand), out var ctrl)) return _s;
        var cell = _s.WidthMeters / Math.Max(1, _s.Cols);
        var tl = GridTopLeft(_s);
        var rel = Matrix4x4.CreateTranslation(-(tl.X + cell * _cols / 2f), -(tl.Y - cell * _rows / 2f), 0) * world * VrMath.Invert(ctrl);
        if (_s.Hand == AnchorKind.RightHand) rel = VrMath.MirrorX(rel);
        var local = rel * VrMath.Invert(BaseT);
        Matrix4x4.Decompose(local, out _, out var q, out var p);
        return _s with { Offset = p, RotationDeg = VrMath.ToEulerDeg(q), WidthMeters = width };
    }

    public Action<WatchSettings>? Committed;
    public float Width => _s.WidthMeters;
    public (float Min, float Max) WidthRange => (0.06f, 0.4f);

    // live drag, not saved yet
    public void Preview(Matrix4x4 world, float width, Devices devices)
    {
        _s = FromWorld(world, devices, width);
        _dirty = true;
    }

    public void Commit() => Committed?.Invoke(_s);

    public void Update(float dt, Devices devices, IBackend backend)
    {
        if (!_s.Enabled)
        {
            Hide();
            return;
        }
        var idx = devices.IndexFor(_s.Hand);
        if (!devices.TryPose(idx, out var ctrl))
        {
            Hide();
            return;
        }

        var w = _cols * CellPx;
        var h = _rows * CellPx;
        if (_tex.Ensure(w, h))
        {
            _rtv?.Dispose();
            _rtv = _dev.Device.CreateRenderTargetView(_tex.Texture!);
            _dirty = true;
        }
        var rel = Shown();
        if (_dirty || idx != _appliedDevice)
        {
            // same cell size whatever the extent
            _overlay.WidthMeters = _s.WidthMeters * _cols / Math.Max(1, _s.Cols);
            _overlay.SetDeviceTransform(idx, rel);
            OpenVR.Overlay.SetOverlayInputMethod(_overlay.Handle, VROverlayInputMethod.None);
            _appliedDevice = idx;
            _dirty = false;
            _lastRender = 0;
        }

        float target = _s.Visibility switch
        {
            WatchVisibility.Always => 1f,
            WatchVisibility.Button => _buttonVisible ? 1f : 0f,
            _ => devices.TryHmd(out var hmd) && Facing(rel * ctrl, hmd, _s.WristAngleDeg) ? 1f : 0f,
        };
        if (Hovered) target = 1f;
        var step = dt / FadeSeconds;
        _fade = target > _fade ? MathF.Min(target, _fade + step) : MathF.Max(target, _fade - step);
        if (_fade <= 0.01f)
        {
            Hide();
            return;
        }

        // 60 fps hovered, 2 fps idle
        var now = Environment.TickCount64;
        var interval = Hovered ? 15 : 500;
        if (now - _lastRender >= interval)
        {
            _lastRender = now;
            _surface.Render(backend, _rtv!, w, h);
            _overlay.SetTexture(_tex.Texture!.NativePointer);
        }
        _overlay.Alpha = _s.Alpha * _fade;
        if (!_shown)
        {
            _overlay.Visible = true;
            _shown = true;
        }
    }

    static bool Facing(Matrix4x4 world, Matrix4x4 hmd, float maxAngleDeg)
    {
        var normal = Vector3.Normalize(new Vector3(world.M31, world.M32, world.M33));
        var toHmd = hmd.Translation - world.Translation;
        if (toHmd.LengthSquared() < 1e-6f) return true;
        return Vector3.Dot(normal, Vector3.Normalize(toHmd)) >= MathF.Cos(maxAngleDeg * MathF.PI / 180f);
    }

    void Hide()
    {
        if (!_shown) return;
        _overlay.Visible = false;
        _shown = false;
        _surface.Post(new UiMouseLeave());
    }

    float Px(Vector2 uv, out float y)
    {
        y = uv.Y * _tex.Height;
        return uv.X * _tex.Width;
    }

    public void Move(Vector2 uv)
    {
        var x = Px(uv, out var y);
        _surface.Post(new UiMouseMove(x, y));
        _lastRender = 0;
    }

    public void Button(MouseButton b, bool down, Vector2 uv)
    {
        Move(uv);
        _surface.Post(new UiMouseButton((int)b, down));
        if (down) Haptic?.Invoke(_s.Hand);
    }

    public void Scroll(Vector2 delta) => _surface.Post(new UiWheel(delta.X, delta.Y));

    public void Leave() => _surface.Post(new UiMouseLeave());

    public void Dispose()
    {
        _surface.Dispose();
        _rtv?.Dispose();
        _tex.Dispose();
        _overlay.Dispose();
    }
}
