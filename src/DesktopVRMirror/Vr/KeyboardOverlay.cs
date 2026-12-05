using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using DesktopVRMirror.Input;
using Valve.VR;
using Vortice.Direct3D11;

namespace DesktopVRMirror.Vr;

// keyboard overlay in the world
sealed class KeyboardOverlay : IMovable, IDisposable
{
    public const int TexWidth = 1600;

    readonly D3DDevice _dev;
    readonly Overlay _overlay;
    // opaque panel behind
    readonly Overlay _back;
    readonly ImGuiSurface _surface;
    readonly OverlayTexture _tex;
    ID3D11RenderTargetView? _rtv;
    KeyboardSettings _s = KeyboardSettings.Default;
    Matrix4x4 _world = Matrix4x4.CreateTranslation(0, 1, -0.6f);
    float _width = KeyboardSettings.Default.WidthMeters;
    bool _shown, _dirty = true;
    long _lastRender;

    public bool Visible { get; private set; }
    public bool Hovered { get; set; }
    public Action<KeyboardSettings>? Committed;

    public KeyboardOverlay(D3DDevice dev, IUiFrontend ui)
    {
        _dev = dev;
        _overlay = new Overlay("dvrm.keyboard", "DesktopVRMirror keyboard");
        _overlay.SortOrder = 200;
        _back = new Overlay("dvrm.keyboard.back", "DesktopVRMirror keyboard back");
        _back.SortOrder = 200;
        _back.SetRaw(OverlayManager.BackPixels, 1, 1);
        OpenVR.Overlay.SetOverlayInputMethod(_back.Handle, VROverlayInputMethod.None);
        _tex = new OverlayTexture(dev);
        _surface = new ImGuiSurface(dev, ui, UiSurfaceKind.Keyboard);
    }

    public string Id => "keyboard";
    public ulong Handle => _overlay.Handle;
    public bool AcceptsLaser => _shown;
    public bool AlwaysActive => true;
    public AnchorKind Anchor => AnchorKind.World;
    public float AspectHW => _s.AspectHW;
    public bool Grabbable => _shown;
    public float Width => _width;
    public (float Min, float Max) WidthRange => (0.3f, 2f);

    public void Configure(KeyboardSettings s)
    {
        if (s == _s) return;
        var placeChanged = s.Position != _s.Position || s.RotationDeg != _s.RotationDeg;
        _s = s;
        _width = s.WidthMeters;
        if (placeChanged && s.RememberPosition && s.PositionSaved) _world = VrMath.Pose(s.Position, s.RotationDeg);
        _dirty = true;
    }

    // below: world pose and height of the window in view
    public void Show(Devices devices, (Matrix4x4 world, float height)? below = null)
    {
        if (Visible) return;
        Visible = true;
        if (_s.RememberPosition && _s.PositionSaved) _world = VrMath.Pose(_s.Position, _s.RotationDeg);
        else Place(devices, below);
        _dirty = true;
    }

    // one-shot reset, watch plane
    public void ResetPlace(Devices devices, (Matrix4x4 world, float height)? watch, (Matrix4x4 world, float height)? below, bool show = true)
    {
        if (show) Visible = true;
        if (watch is { } w) PlaceOnWatch(w.world, w.height);
        else Place(devices, below);
        _dirty = true;
        if (_s.PositionSaved) Commit();
    }

    // one-shot, given pose
    public void PlaceAt(Matrix4x4 world)
    {
        Visible = true;
        _world = world;
        _dirty = true;
        if (_s.PositionSaved) Commit();
    }

    // standing space moved
    public void Shift(Matrix4x4 delta)
    {
        if (_s.RememberPosition && _s.PositionSaved) return;
        _world *= delta;
        _dirty = true;
    }

    public float Height => _width * _s.AspectHW;

    // above the watch, level
    void PlaceOnWatch(Matrix4x4 w, float watchH)
    {
        var n = Vector3.Normalize(new Vector3(w.M31, w.M32, w.M33));
        var x = Vector3.Cross(Vector3.UnitY, n);
        if (x.LengthSquared() < 1e-3f) x = new Vector3(w.M11, w.M12, w.M13);
        x = Vector3.Normalize(x);
        var y = Vector3.Cross(n, x);
        var kbH = _width * _s.AspectHW;
        var p = w.Translation + y * (watchH / 2f + kbH / 2f + 0.02f);
        _world = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, n.X, n.Y, n.Z, 0, p.X, p.Y, p.Z, 1);
    }

    void Place(Devices devices, (Matrix4x4 world, float height)? below)
    {
        if (below is { } b && devices.TryHmd(out var hmd))
        {
            var up = Vector3.Normalize(new Vector3(b.world.M21, b.world.M22, b.world.M23));
            var normal = Vector3.Normalize(new Vector3(b.world.M31, b.world.M32, b.world.M33));
            var kbH = _width * _s.AspectHW;
            var pos = b.world.Translation - up * (b.height / 2f + kbH / 2f + 0.04f) + normal * 0.03f;
            _world = Matrix4x4.CreateTranslation(pos);
            FaceToward(hmd.Translation, 1f);
        }
        else
        {
            // low, tilted toward the user
            var front = Placement.InFront(devices, 0.55f, 0.45f);
            _world = Matrix4x4.CreateRotationX(-30f * MathF.PI / 180f) * front;
        }
    }

    public void Hide()
    {
        Visible = false;
        if (!_shown) return;
        _overlay.Visible = false;
        _back.Visible = false;
        _shown = false;
        _surface.Post(new UiMouseLeave());
    }

    public bool TryWorld(Devices devices, out Matrix4x4 world)
    {
        world = _world;
        return true;
    }

    public void Preview(Matrix4x4 world, float width, Devices devices)
    {
        // grab keeps position, facing decides rotation
        if (_s.FaceUser) world = VrMath.Pose(world.Translation, Quaternion.CreateFromRotationMatrix(_world));
        _world = world;
        _width = width;
        _dirty = true;
    }

    public void Commit()
    {
        Matrix4x4.Decompose(_world, out _, out var q, out var p);
        Committed?.Invoke(_s with { Position = p, RotationDeg = VrMath.ToEulerDeg(q), WidthMeters = _width, PositionSaved = true });
    }

    public void Update(IBackend backend, Devices devices, float dt, bool grabbed)
    {
        if (!Visible) return;
        // face the user only while dragged
        if (_s.FaceUser && grabbed && devices.TryHmd(out var hmd)) FaceToward(hmd.Translation, 1f);
        var w = TexWidth;
        var h = Math.Max(64, (int)(TexWidth * _s.AspectHW));
        if (_tex.Ensure(w, h))
        {
            _rtv?.Dispose();
            _rtv = _dev.Device.CreateRenderTargetView(_tex.Texture!);
            _dirty = true;
        }
        if (_dirty)
        {
            _overlay.WidthMeters = _width;
            _overlay.Alpha = _s.Alpha;
            _overlay.SetWorldTransform(_world);
            OpenVR.Overlay.SetOverlayInputMethod(_overlay.Handle, VROverlayInputMethod.None);
            _back.WidthMeters = _width;
            _back.Alpha = _s.Alpha;
            _back.TexelAspect = (float)w / h;
            _back.SetWorldTransform(Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, -0.001f) * _world);
            _dirty = false;
            _lastRender = 0;
        }
        var now = Environment.TickCount64;
        if (now - _lastRender >= (Hovered ? 15 : 250))
        {
            _lastRender = now;
            _surface.Render(backend, _rtv!, w, h);
            _overlay.SetTexture(_tex.Texture!.NativePointer);
        }
        if (!_shown)
        {
            _overlay.Visible = true;
            _back.Visible = true;
            _shown = true;
        }
    }

    // smooth turn to the viewer
    void FaceToward(Vector3 eye, float t)
    {
        var pos = _world.Translation;
        var z = eye - pos;
        if (z.LengthSquared() < 1e-4f) return;
        z = Vector3.Normalize(z);
        if (MathF.Abs(z.Y) > 0.98f) return;
        var x = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z));
        var y = Vector3.Cross(z, x);
        var target = Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
        Matrix4x4.Decompose(_world, out _, out var cur, out _);
        if (MathF.Abs(Quaternion.Dot(cur, target)) > 0.99999f) return;
        var q = Quaternion.Slerp(cur, target, MathF.Min(1f, t));
        _world = VrMath.Pose(pos, q);
        _dirty = true;
    }

    public void Move(Vector2 uv)
    {
        _surface.Post(new UiMouseMove(uv.X * _tex.Width, uv.Y * _tex.Height));
        _lastRender = 0;
    }

    public void Button(MouseButton b, bool down, Vector2 uv)
    {
        Move(uv);
        _surface.Post(new UiMouseButton((int)b, down));
    }

    public void Scroll(Vector2 delta) => _surface.Post(new UiWheel(delta.X, delta.Y));

    public void Leave() => _surface.Post(new UiMouseLeave());

    public void Dispose()
    {
        _surface.Dispose();
        _rtv?.Dispose();
        _tex.Dispose();
        _overlay.Dispose();
        _back.Dispose();
    }
}
