using System.Numerics;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Input;
using Valve.VR;
using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Vr;

// something the laser can hit
interface ILaserTarget
{
    string Id { get; }
    ulong Handle { get; }
    bool AcceptsLaser { get; }
    AnchorKind Anchor { get; }

    // visible height / width
    float AspectHW { get; }

    // laser shows on it in any mode
    bool AlwaysActive => false;

    // tip touch presses, needs IMovable
    bool Pokeable => false;
    void Move(Vector2 uv);
    void Button(MouseButton b, bool down, Vector2 uv);
    void Scroll(Vector2 delta);
    void Leave();
}

struct Hit
{
    public ILaserTarget Target;
    public Vector3 Point, Normal;
    public Vector2 Uv;
    public float Distance;
}

sealed class GrabState
{
    public int Hand;
    public MirrorOverlay Overlay = null!;
    public Matrix4x4 Offset, LastCtrl;
    public Vector3 PointLocal, NormalLocal;
    public Hit Hit;
    public float Width;
}

// UI overlay the grip can move
interface IMovable : ILaserTarget
{
    bool Grabbable { get; }
    float Width { get; }
    (float Min, float Max) WidthRange { get; }
    bool TryWorld(Devices devices, out Matrix4x4 world);
    void Preview(Matrix4x4 world, float width, Devices devices);
    void Commit();
}

sealed class MoveGrab
{
    public int Hand;
    public IMovable Target = null!;
    public Matrix4x4 Offset;
    public float Width, StartWidth;
    public Vector3 PointLocal, NormalLocal;
    public Hit? Hit;
}

sealed class PressState
{
    public ILaserTarget Target = null!;
    public Vector2 StartUv, LastUv;
    public Vector3 StartPoint;
    public double Time;
    public bool Sent, Dragging;
    // drag radius, rad
    public float Lock;
}

// laser, clicks, grab
sealed class Interaction : IDisposable
{
    const float NearGrab = 0.10f, AttachDistance = 0.15f, DeadZone = 0.15f;
    // extra turn ramp, m
    const float TurnNear = 0.5f, TurnFar = 2.5f, TurnExtra = 0.5f;
    const double DoubleTap = 0.4, LongPress = 0.8, StickHold = 1.0;
    // click lock radius, rad
    const float ClickLock = 0.0175f;
    // second click snaps to first
    const float DoubleClickLock = 0.05f;

    readonly VrInput _input;
    readonly FocusGuard _guard = new();
    readonly LaserVisual[] _lasers;
    readonly Hit?[] _hits = new Hit?[2];
    readonly Hit?[] _poke = new Hit?[2];
    readonly bool[] _pokeDown = new bool[2], _pokeHover = new bool[2], _pokeArmed = new bool[2];
    readonly Vector2[] _pokeUv = new Vector2[2];
    readonly ILaserTarget?[] _hover = new ILaserTarget?[2];
    readonly PressState?[] _press = new PressState?[2];
    // last plain click per hand
    readonly ILaserTarget?[] _clickTarget = new ILaserTarget?[2];
    readonly Vector2[] _clickUv = new Vector2[2];
    readonly Vector3[] _clickPoint = new Vector3[2];
    readonly double[] _clickAt = new double[2], _clickUpAt = new double[2];
    readonly double _doubleClickSec = GetDoubleClickTime() / 1000.0;
    readonly double[] _lastGrip = new double[2], _lastStick = new double[2], _stickDownAt = new double[2];
    readonly string?[] _lastGripId = new string?[2];
    readonly bool[] _stickHoldFired = new bool[2];
    readonly bool[] _gazeHold = new bool[2];
    readonly SpaceDrag _space = new();
    readonly double[] _dragTapAt = new double[2];
    readonly float[] _scrollAcc = new float[2];
    GrabState? _grab;
    MoveGrab? _move;
    int _desktopOwner = -1;
    double _desktopIdleSince;
    double _time;
    float _dt;

    public bool InteractMode { get; set; }
    // only in double-click mode
    bool Interacting => InteractMode && Options.LaserMode == LaserMode.DoubleClick;
    public InputOptions Options { get; set; } = InputOptions.Default;
    public string? HoveredId => _hover[1]?.Id ?? _hover[0]?.Id;
    public string? GrabbedId => _grab?.Overlay.Id;
    public ILaserTarget? LastHoveredDesktop { get; private set; }
    public bool Blocking => _input.Blocking;
    readonly bool[] _block = new bool[2];
    readonly bool[] _gameHeld = new bool[2];
    readonly uint[] _releaseAt = new uint[2];
    // game frames queued before release
    const uint FramesInFlight = 3;
    static readonly uint TimingSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Compositor_FrameTiming>();
    public string? MovingId => _move?.Target.Id;

    // scene app frame, 0 = none
    static uint GameFrame()
    {
        if (OpenVR.Applications.GetCurrentSceneProcessId() == 0) return 0;
        var t = new Compositor_FrameTiming { m_nSize = TimingSize };
        return OpenVR.Compositor.GetFrameTiming(ref t, 0) ? t.m_nFrameIndex : 0;
    }

    public event Action? ToggleClickThroughAll;
    public event Action<string>? FaceRequested;

    public Interaction(VrInput input)
    {
        _input = input;
        _lasers = new[] { new LaserVisual("left", 0x5AA0FF, 0xFFFFFF), new LaserVisual("right", 0x5AA0FF, 0xFFFFFF) };
    }

    public void Update(float dt, Devices devices, IReadOnlyList<ILaserTarget> targets, Settings settings, Action<MirrorOverlay> changed)
    {
        _time += dt;
        _dt = dt;
        var active = Interacting || Options.LaserMode == LaserMode.Always;
        bool Live(Hit? x) => x is { } v && (active || v.Target.AlwaysActive);
        var dashboard = OpenVR.Overlay.IsDashboardVisible();
        var drawing = Room is { Tool: RoomTool.Draw } && !dashboard && _grab == null && _move == null;
        // block only the pointing hand
        for (int h = 0; h < 2; h++)
        {
            ref var bi = ref _input.Hands[h];
            // game hold released and seen by the game
            var held = !_input.BlockingHand[h] && (bi.Click.Down || bi.Grip.Down);
            if (held) _gameHeld[h] = true;
            else if (_gameHeld[h])
            {
                _gameHeld[h] = false;
                var f = GameFrame();
                _releaseAt[h] = f == 0 ? 0 : f + FramesInFlight;
            }
            if (_releaseAt[h] != 0 && GameFrame() is var now && (now == 0 || now >= _releaseAt[h])) _releaseAt[h] = 0;
            var free = _input.BlockingHand[h] || (!held && _releaseAt[h] == 0);
            _block[h] = drawing || _grab?.Hand == h || _move?.Hand == h || (Options.BlockGameWhenPointing && Live(_hits[h]) && free);
            // stick centered first
            if (_block[h] && !_input.BlockingHand[h] && _input.Hands[h].Stick.Length() > 0.2f) _block[h] = false;
        }
        _input.Update(_block, Options.PointerPose, Options.PointerPitchDeg, Options.PointerYawDeg, Options.ControllersOnly);
        var hmdOk = devices.TryHmd(out var hmd);
        var hmdPos = hmd.Translation;
        if (!drawing && Room != null) EndDrawHands();

        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref _input.Hands[h];
            ModeButtons(h, hi);
            _hits[h] = hi.PoseValid && !dashboard ? Cast(h, hi.Pose, targets) : null;
            if (Options.GazeOnly && hmdOk) _hits[h] = GazeFilter(h, hi, _hits[h], hmd);
            _poke[h] = hi.PoseValid && !dashboard && _grab == null && _move == null ? Poke(h, hi.Pose.Translation, targets, devices, hmdPos) : null;
        }

        if (_move != null) UpdateMove(dt, devices);
        else if (_grab != null) UpdateGrab(dt, devices, settings, changed);
        else if (!TryStartMove(devices)) TryStartGrab(devices, settings);

        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref _input.Hands[h];
            if (drawing && DrawHand(h, Live(_hits[h]) || _poke[h] != null || _press[h] != null, hmdPos)) continue;
            if (_poke[h] is { } ph)
            {
                PokePointer(h, ph);
                _lasers[h].ShowPoke(ph.Point, ph.Normal, _pokeDown[h]);
                continue;
            }
            PokePointer(h, null);
            var hit = _hits[h];
            var showLaser = hi.PoseValid && !dashboard && (_grab == null || _grab.Hand == h)
                && (Interacting || _grab != null || (hit is { } hv && (Options.LaserMode == LaserMode.Always || hv.Target.AlwaysActive)));
            if (showLaser)
            {
                var origin = hi.Pose.Translation;
                var dir = -Vector3.Normalize(new Vector3(hi.Pose.M31, hi.Pose.M32, hi.Pose.M33));
                var len = hit?.Distance ?? 0.6f;
                _lasers[h].Show(origin, dir, len, hmdPos, hit?.Point, hit?.Normal ?? Vector3.UnitZ, hi.Click.Down);
            }
            else _lasers[h].Hide();

            if (_grab != null || _move != null || !Live(hit)) SetHover(h, null);
            else Pointer(h, hi, hit);
        }
        UpdateSpaceDrag();

        // end of desktop interaction
        var desktopBusy = (_hover[0] is DesktopTarget) || (_hover[1] is DesktopTarget) || _press[0] != null || _press[1] != null;
        if (desktopBusy) _desktopIdleSince = _time;
        else if (_time - _desktopIdleSince > 0.3) _guard.End(Options.ReturnCursor, !Options.GiveFocus);
    }

    // room drawing, rays to the floor
    public RoomBounds? Room { get; set; }

    // press started off overlays
    readonly bool[] _drawHeld = new bool[2];

    // false: hand works on an overlay
    bool DrawHand(int h, bool onTarget, Vector3 hmdPos)
    {
        var room = Room!;
        if (room.StrokeHand != h && onTarget)
        {
            _drawHeld[h] = false;
            return false;
        }
        PokePointer(h, null);
        SetHover(h, null);
        ref var hi = ref _input.Hands[h];
        if (!hi.PoseValid)
        {
            _lasers[h].Hide();
            _drawHeld[h] = false;
            room.DrawInput(h, null, false);
            return true;
        }
        if (hi.Click.Pressed) _drawHeld[h] = true;
        if (!hi.Click.Down) _drawHeld[h] = false;
        var origin = hi.Pose.Translation;
        var dir = -Vector3.Normalize(new Vector3(hi.Pose.M31, hi.Pose.M32, hi.Pose.M33));
        var hit = room.FloorHit(origin, dir);
        if (hi.Click.Pressed && hit != null && Options.Haptics) _input.Haptic((Hand)h, 0.02f, 0.4f);
        _lasers[h].Show(origin, dir, hit is { } p ? Vector3.Distance(origin, p) : 0.6f, hmdPos, hit, Vector3.UnitY, hi.Click.Down);
        room.DrawInput(h, hit, _drawHeld[h]);
        return true;
    }

    void EndDrawHands()
    {
        for (int h = 0; h < 2; h++)
        {
            if (Room!.StrokeHand == h) Room.DrawInput(h, null, false);
            _drawHeld[h] = false;
        }
    }

    public bool SpaceOffset => _space.Offset;

    public void ResetSpaceDrag() => _space.Reset();

    // SteamVR bound action
    void UpdateSpaceDrag()
    {
        if (!Options.SpaceDrag)
        {
            if (_input.Hands[0].Space.Pressed || _input.Hands[1].Space.Pressed) Log.Info("Space drag press ignored: off");
            _space.Reset();
            return;
        }
        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref _input.Hands[h];
            if (!hi.Space.Pressed) continue;
            if (_hover[h] != null || _space.Hand >= 0 || _grab != null || _move != null)
            {
                Log.Info($"Space drag press hand {h} ignored: busy");
                continue;
            }
            // double tap resets
            if (_time - _dragTapAt[h] < DoubleTap)
            {
                _dragTapAt[h] = 0;
                _space.Reset();
                if (Options.Haptics) _input.Haptic((Hand)h, 0.06f, 0.6f);
                continue;
            }
            _space.Begin(h, _time);
        }
        if (_space.Hand >= 0 && !_input.Hands[_space.Hand].Space.Down)
        {
            var hand = _space.Hand;
            if (_space.End(_time)) _dragTapAt[hand] = _time;
        }
        _space.Update();
    }

    // started in view: kept until release
    Hit? GazeFilter(int h, HandInput hi, Hit? hit, Matrix4x4 hmd)
    {
        // keyboard and watch exempt
        if (hit is { Target: KeyboardOverlay or WatchOverlay }) return hit;
        var inView = hit is { } x && InGaze(hmd, x.Point, Options.GazeConeDeg);
        var held = hi.Click.Down || hi.Grip.Down || hi.Alt.Down || hi.Mid.Down || _press[h] != null;
        _gazeHold[h] = held && (_gazeHold[h] || inView);
        return inView || _gazeHold[h] ? hit : null;
    }

    // point inside the view cone
    public static bool InGaze(Matrix4x4 hmd, Vector3 point, float coneDeg)
    {
        var to = point - hmd.Translation;
        if (to.LengthSquared() < 1e-6f) return true;
        var fwd = -Vector3.Normalize(new Vector3(hmd.M31, hmd.M32, hmd.M33));
        return Vector3.Dot(Vector3.Normalize(to), fwd) >= MathF.Cos(coneDeg * 0.5f * MathF.PI / 180f);
    }

    Hit? Cast(int hand, Matrix4x4 pose, IReadOnlyList<ILaserTarget> targets)
    {
        var origin = pose.Translation;
        var dir = -Vector3.Normalize(new Vector3(pose.M31, pose.M32, pose.M33));
        var p = new VROverlayIntersectionParams_t
        {
            vSource = new HmdVector3_t { v0 = origin.X, v1 = origin.Y, v2 = origin.Z },
            vDirection = new HmdVector3_t { v0 = dir.X, v1 = dir.Y, v2 = dir.Z },
            eOrigin = ETrackingUniverseOrigin.TrackingUniverseStanding,
        };
        var own = hand == 0 ? AnchorKind.LeftHand : AnchorKind.RightHand;
        Hit? best = null;
        foreach (var t in targets)
        {
            if (!t.AcceptsLaser || t.Anchor == own) continue;
            var r = new VROverlayIntersectionResults_t();
            if (!OpenVR.Overlay.ComputeOverlayIntersection(t.Handle, ref p, ref r)) continue;
            if (best != null && r.fDistance >= best.Value.Distance) continue;
            // v is in width units around 0.5
            var uv = new Vector2(r.vUVs.v0, 0.5f - (r.vUVs.v1 - 0.5f) / MathF.Max(0.01f, t.AspectHW));
            // hit area is square, drop misses
            if (uv.X is < 0f or > 1f || uv.Y is < 0f or > 1f) continue;
            best = new Hit
            {
                Target = t,
                Point = new Vector3(r.vPoint.v0, r.vPoint.v1, r.vPoint.v2),
                Normal = new Vector3(r.vNormal.v0, r.vNormal.v1, r.vNormal.v2),
                Uv = uv,
                Distance = r.fDistance,
            };
        }
        return best;
    }

    const float PokeZone = 0.03f, PokePress = 0.004f, PokeRelease = 0.012f;

    // tip near a pokeable target, Distance is depth in front
    Hit? Poke(int hand, Vector3 tip, IReadOnlyList<ILaserTarget> targets, Devices devices, Vector3 hmd)
    {
        var own = hand == 0 ? AnchorKind.LeftHand : AnchorKind.RightHand;
        foreach (var t in targets)
        {
            if (!t.Pokeable || !t.AcceptsLaser || t.Anchor == own || t is not IMovable m || !m.TryWorld(devices, out var w)) continue;
            var c = w.Translation;
            var n = Vector3.Normalize(new Vector3(w.M31, w.M32, w.M33));
            if (Vector3.Dot(hmd - c, n) < 0) n = -n;
            var d = Vector3.Dot(tip - c, n);
            if (d is < -PokeZone or > PokeZone) continue;
            var src = tip + n * 0.1f;
            var p = new VROverlayIntersectionParams_t
            {
                vSource = new HmdVector3_t { v0 = src.X, v1 = src.Y, v2 = src.Z },
                vDirection = new HmdVector3_t { v0 = -n.X, v1 = -n.Y, v2 = -n.Z },
                eOrigin = ETrackingUniverseOrigin.TrackingUniverseStanding,
            };
            var r = new VROverlayIntersectionResults_t();
            if (!OpenVR.Overlay.ComputeOverlayIntersection(t.Handle, ref p, ref r)) continue;
            var uv = new Vector2(r.vUVs.v0, 0.5f - (r.vUVs.v1 - 0.5f) / MathF.Max(0.01f, t.AspectHW));
            if (uv.X is < 0f or > 1f || uv.Y is < 0f or > 1f) continue;
            return new Hit { Target = t, Point = tip - n * d, Normal = n, Uv = uv, Distance = d };
        }
        return null;
    }

    void PokePointer(int h, Hit? hit)
    {
        if (hit is not { } p)
        {
            if (!_pokeHover[h]) return;
            if (_pokeDown[h]) _hover[h]?.Button(MouseButton.Left, false, _pokeUv[h]);
            _pokeDown[h] = _pokeHover[h] = _pokeArmed[h] = false;
            SetHover(h, null);
            return;
        }
        SetHover(h, p.Target);
        _pokeHover[h] = true;
        p.Target.Move(p.Uv);
        // press only coming from the front
        if (p.Distance > PokeRelease) _pokeArmed[h] = true;
        if (!_pokeDown[h] && _pokeArmed[h] && p.Distance < PokePress)
        {
            p.Target.Button(MouseButton.Left, true, p.Uv);
            _pokeDown[h] = true;
            _pokeArmed[h] = false;
            if (Options.Haptics) _input.Haptic((Hand)h, 0.03f, 0.5f);
        }
        else if (_pokeDown[h] && p.Distance > PokeRelease)
        {
            p.Target.Button(MouseButton.Left, false, p.Uv);
            _pokeDown[h] = false;
        }
        _pokeUv[h] = p.Uv;
    }

    void ModeButtons(int h, HandInput hi)
    {
        if (hi.StickClick.Pressed)
        {
            _stickDownAt[h] = _time;
            _stickHoldFired[h] = false;
            if (Options.LaserMode == LaserMode.DoubleClick && _time - _lastStick[h] < DoubleTap)
            {
                InteractMode = !InteractMode;
                Log.Info($"Interaction mode {(InteractMode ? "on" : "off")}");
                if (Options.Haptics) _input.Haptic((Hand)h, 0.05f, 0.5f);
                _lastStick[h] = 0;
            }
            else _lastStick[h] = _time;
        }
        if (hi.StickClick.Down && !_stickHoldFired[h] && _time - _stickDownAt[h] > StickHold)
        {
            _stickHoldFired[h] = true;
            _lastStick[h] = 0;
            ToggleClickThroughAll?.Invoke();
            if (Options.Haptics) _input.Haptic((Hand)h, 0.1f, 0.6f);
        }
    }

    void SetHover(int h, ILaserTarget? t)
    {
        if (_hover[h] == t) return;
        if (_press[h] is { } pr)
        {
            Finish(h, pr, pr.LastUv);
            _press[h] = null;
        }
        _hover[h]?.Leave();
        _hover[h] = t;
    }

    public Func<long>? PhysicalMouseTicks;

    public void SetLaserColors(uint beam, uint cursor)
    {
        foreach (var l in _lasers) l.SetColors(beam, cursor);
    }
    bool _mouseOwns;
    readonly Vector2?[] _uvAtIdle = new Vector2?[2];

    // real mouse wins until idle 2 s and the laser moves
    bool MouseOwns(int h, Vector2 uv)
    {
        var last = PhysicalMouseTicks?.Invoke() ?? 0;
        if (last != 0 && Environment.TickCount64 - last < 2000)
        {
            if (!_mouseOwns) _guard.Cancel();
            _mouseOwns = true;
            _uvAtIdle[0] = _uvAtIdle[1] = null;
            return true;
        }
        if (!_mouseOwns) return false;
        if (_uvAtIdle[h] is not { } start)
        {
            _uvAtIdle[h] = uv;
            return true;
        }
        if (Vector2.Distance(uv, start) < 0.02f) return true;
        _mouseOwns = false;
        return false;
    }

    void Pointer(int h, HandInput hi, Hit? hit)
    {
        var t = hit?.Target;
        if (t is DesktopTarget && hit is { } hv && MouseOwns(h, hv.Uv)) t = null;
        // one real cursor: owner hand only
        if (t is DesktopTarget && _desktopOwner != h && _desktopOwner >= 0 && _hover[_desktopOwner] is DesktopTarget && !hi.Click.Pressed)
            t = null;
        SetHover(h, t);
        if (t == null || hit == null) return;
        if (t is DesktopTarget)
        {
            _desktopOwner = h;
            LastHoveredDesktop = t;
            _guard.Begin();
        }
        var uv = hit.Value.Uv;
        if (hi.Click.Pressed && DoubleClickUv(h, t, hit.Value) is { } first) uv = first;
        // cursor held until drag
        if ((_press[h] is not { Dragging: false } && !HoldForDouble(h, t, hit.Value)) || hi.Click.Pressed) t.Move(uv);

        Buttons(h, hi, t, hit.Value, uv);

        if (hi.Alt.Pressed) Click(t, MouseButton.Right, uv, h);
        if (hi.Mid.Pressed) Click(t, MouseButton.Middle, uv, h);

        var s = Curve(hi.Stick.Y);
        if (s != 0 && !hi.Grip.Down)
        {
            _scrollAcc[h] += s * 90f * _dt;
            if (MathF.Abs(_scrollAcc[h]) >= 1f)
            {
                var steps = MathF.Truncate(_scrollAcc[h]);
                _scrollAcc[h] -= steps;
                t.Scroll(new Vector2(0, steps / 6f));
            }
        }
    }

    // still cursor between clicks
    bool HoldForDouble(int h, ILaserTarget t, Hit hit) =>
        _press[h] == null && _clickTarget[h] == t && _time - _clickUpAt[h] <= _doubleClickSec
        && Vector3.Distance(hit.Point, _clickPoint[h]) <= DoubleClickLock * MathF.Max(hit.Distance, 0.05f);

    // press point of the first click
    Vector2? DoubleClickUv(int h, ILaserTarget t, Hit hit)
    {
        if (_clickTarget[h] != t || _time - _clickAt[h] > _doubleClickSec) return null;
        if (Vector3.Distance(hit.Point, _clickPoint[h]) > DoubleClickLock * MathF.Max(hit.Distance, 0.05f)) return null;
        return _clickUv[h];
    }

    void Buttons(int h, HandInput hi, ILaserTarget t, Hit hit, Vector2 pressUv)
    {
        var uv = hi.Click.Pressed ? pressUv : hit.Uv;
        var longPress = Options.LongPressRightClick && t is DesktopTarget;
        if (hi.Click.Pressed)
        {
            // second click: wider lock
            var second = DoubleClickUv(h, t, hit) != null;
            _press[h] = new PressState
            {
                Target = t, StartUv = uv, LastUv = uv, Time = _time,
                StartPoint = second ? _clickPoint[h] : hit.Point,
                Lock = second ? DoubleClickLock : ClickLock,
            };
            if (!longPress)
            {
                t.Button(MouseButton.Left, true, uv);
                _press[h]!.Sent = true;
            }
            if (Options.Haptics) _input.Haptic((Hand)h);
        }
        if (_press[h] is not { } pr) return;
        pr.LastUv = uv;
        if (!pr.Dragging && Vector3.Distance(hit.Point, pr.StartPoint) > pr.Lock * MathF.Max(hit.Distance, 0.05f))
        {
            if (!pr.Sent) t.Button(MouseButton.Left, true, pr.StartUv);
            t.Move(uv);
            pr.Sent = pr.Dragging = true;
        }
        if (!pr.Sent && _time - pr.Time > LongPress)
        {
            Click(t, MouseButton.Right, pr.StartUv, h);
            _press[h] = null;
            return;
        }
        if (hi.Click.Released)
        {
            Finish(h, pr, uv);
            _press[h] = null;
            // shaky first click counts
            // keyboard: no double snap
            _clickTarget[h] = pr.Lock == DoubleClickLock || t is KeyboardOverlay ? null : t;
            _clickUv[h] = pr.StartUv;
            _clickPoint[h] = pr.StartPoint;
            _clickAt[h] = pr.Time;
            _clickUpAt[h] = _time;
        }
    }

    void Finish(int h, PressState pr, Vector2 uv)
    {
        if (!pr.Sent) pr.Target.Button(MouseButton.Left, true, pr.StartUv);
        pr.Target.Button(MouseButton.Left, false, pr.Dragging ? uv : pr.StartUv);
    }

    void Click(ILaserTarget t, MouseButton b, Vector2 uv, int h)
    {
        t.Button(b, true, uv);
        t.Button(b, false, uv);
        if (Options.Haptics) _input.Haptic((Hand)h, 0.03f, 0.4f);
    }

    static float Curve(float v)
    {
        var a = MathF.Abs(v);
        if (a < DeadZone) return 0;
        var n = (a - DeadZone) / (1 - DeadZone);
        return MathF.Sign(v) * n * n;
    }

    void TryStartGrab(Devices devices, Settings settings)
    {
        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref _input.Hands[h];
            if (!hi.Grip.Pressed || _hits[h] is not { Target: DesktopTarget dt } hit) continue;
            if (!Interacting && Options.LaserMode != LaserMode.Always && hit.Distance > NearGrab) continue;
            var o = dt.Overlay;
            if (o.S.Locked || settings.AllLocked || o.Grid != null) continue;

            if (_lastGripId[h] == o.Id && _time - _lastGrip[h] < DoubleTap)
            {
                _lastGrip[h] = 0;
                FaceRequested?.Invoke(o.Id);
                continue;
            }
            _lastGrip[h] = _time;
            _lastGripId[h] = o.Id;

            if (!OverlayManager.TryWorldPose(o.S, devices, out var world)) continue;
            SetHover(h, null);
            _grab = new GrabState
            {
                Hand = h,
                Overlay = o,
                Offset = world * VrMath.Invert(hi.Pose),
                LastCtrl = hi.Pose,
                PointLocal = Vector3.Transform(hit.Point, VrMath.Invert(world)),
                NormalLocal = Vector3.TransformNormal(hit.Normal, VrMath.Invert(world)),
                Hit = hit,
                Width = o.S.Width,
            };
            if (Options.Haptics) _input.Haptic((Hand)h, 0.03f, 0.5f);
            Log.Info($"Grab {o.Id} hand {h}");
            return;
        }
    }

    void UpdateGrab(float dt, Devices devices, Settings settings, Action<MirrorOverlay> changed)
    {
        var g = _grab!;
        ref var hi = ref _input.Hands[g.Hand];
        var o = g.Overlay;
        if (!hi.PoseValid) return;
        if (!hi.Grip.Down || o.S.Locked || settings.AllLocked)
        {
            Release(devices, changed);
            return;
        }

        var ctrl = hi.Pose;
        var world = ExtraTurn(g.Offset * ctrl, g.LastCtrl, ctrl);
        g.LastCtrl = ctrl;
        var origin = ctrl.Translation;
        var dir = -Vector3.Normalize(new Vector3(ctrl.M31, ctrl.M32, ctrl.M33));
        var v = Curve(hi.Stick.Y);
        if (v != 0)
        {
            if (hi.Click.Down)
            {
                // around the center
                o.S.Width = Math.Clamp(o.S.Width * (1f + v * 1.5f * dt), Limits.WidthMin, Limits.WidthMax);
            }
            else
            {
                var pos = world.Translation + dir * (v * 2.5f * dt);
                var dist = Vector3.Dot(pos - origin, dir);
                if (dist is >= 0.2f and <= 20f) world.Translation = pos;
            }
        }
        if (Options.KeepUpright && o.S.Anchor == AnchorKind.World) world = Upright(world);
        g.Offset = world * VrMath.Invert(ctrl);
        SetAnchorRelative(o, world, devices);
        changed(o);
        Follow(g.Hand, g.Hit, g.PointLocal, g.NormalLocal, o.S.Width / MathF.Max(g.Width, 0.01f), world, origin, dir);
    }

    // far screens turn up to 1.5x
    internal static Matrix4x4 ExtraTurn(Matrix4x4 world, Matrix4x4 prev, Matrix4x4 ctrl)
    {
        var k = TurnExtra * Math.Clamp((Vector3.Distance(world.Translation, ctrl.Translation) - TurnNear) / (TurnFar - TurnNear), 0f, 1f);
        if (k <= 0) return world;
        var d = Quaternion.Concatenate(Quaternion.Inverse(Rot(prev)), Rot(ctrl));
        var t = world.Translation;
        world.Translation = Vector3.Zero;
        world *= Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(Quaternion.Identity, d, k));
        world.Translation = t;
        return world;
    }

    static Quaternion Rot(Matrix4x4 m)
    {
        m.Translation = Vector3.Zero;
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // cursor follows grabbed target
    void Follow(int h, Hit start, Vector3 pointLocal, Vector3 normalLocal, float scale, Matrix4x4 world, Vector3 origin, Vector3 dir)
    {
        if (_hits[h] is { } cur && cur.Target != start.Target) return;
        var hit = start;
        hit.Point = Vector3.Transform(pointLocal * scale, world);
        hit.Normal = Vector3.Normalize(Vector3.TransformNormal(normalLocal, world));
        // back onto the ray
        var den = Vector3.Dot(dir, hit.Normal);
        if (MathF.Abs(den) > 0.05f)
        {
            var t = Vector3.Dot(hit.Point - origin, hit.Normal) / den;
            if (t > 0) hit.Point = origin + dir * t;
        }
        hit.Distance = Vector3.Distance(origin, hit.Point);
        _hits[h] = hit;
    }

    bool TryStartMove(Devices devices)
    {
        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref _input.Hands[h];
            if (!hi.Grip.Pressed || _hits[h] is not { Target: IMovable m } hit || !m.Grabbable) continue;
            if (!m.TryWorld(devices, out var world)) continue;
            SetHover(h, null);
            var inv = VrMath.Invert(world);
            _move = new MoveGrab
            {
                Hand = h, Target = m, Offset = world * VrMath.Invert(hi.Pose), Width = m.Width, StartWidth = m.Width,
                PointLocal = Vector3.Transform(hit.Point, inv), NormalLocal = Vector3.TransformNormal(hit.Normal, inv), Hit = hit,
            };
            if (Options.Haptics) _input.Haptic((Hand)h, 0.03f, 0.5f);
            return true;
        }
        return false;
    }

    void UpdateMove(float dt, Devices devices)
    {
        var g = _move!;
        ref var hi = ref _input.Hands[g.Hand];
        if (!hi.PoseValid) return;
        var world = g.Offset * hi.Pose;
        var v = Curve(hi.Stick.Y);
        if (v != 0)
        {
            if (hi.Click.Down)
            {
                var (min, max) = g.Target.WidthRange;
                g.Width = Math.Clamp(g.Width * (1f + v * 1.5f * dt), min, max);
            }
            else
            {
                var dir = -Vector3.Normalize(new Vector3(hi.Pose.M31, hi.Pose.M32, hi.Pose.M33));
                var pos = world.Translation + dir * (v * 2.5f * dt);
                var dist = Vector3.Dot(pos - hi.Pose.Translation, dir);
                if (dist is >= 0.1f and <= 10f) world.Translation = pos;
                g.Offset = world * VrMath.Invert(hi.Pose);
            }
        }
        g.Target.Preview(world, g.Width, devices);
        if (g.Hit is { } gh && g.Target.TryWorld(devices, out var shown))
            Follow(g.Hand, gh, g.PointLocal, g.NormalLocal, g.Width / MathF.Max(g.StartWidth, 0.01f), shown, hi.Pose.Translation,
                -Vector3.Normalize(new Vector3(hi.Pose.M31, hi.Pose.M32, hi.Pose.M33)));
        if (!hi.Grip.Down)
        {
            _move = null;
            g.Target.Commit();
        }
    }

    static Matrix4x4 Upright(Matrix4x4 m)
    {
        var z = new Vector3(m.M31, m.M32, m.M33);
        var scale = z.Length();
        z /= scale;
        if (MathF.Abs(z.Y) > 0.98f) return m;
        var x = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z));
        var y = Vector3.Cross(z, x);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, m.M41, m.M42, m.M43, 1);
    }

    static void SetAnchorRelative(MirrorOverlay o, Matrix4x4 world, Devices devices)
    {
        if (o.S.Anchor == AnchorKind.World) o.S.Transform = world;
        else if (devices.TryPose(devices.IndexFor(o.S.Anchor), out var dev)) o.S.Transform = world * VrMath.Invert(dev);
    }

    void Release(Devices devices, Action<MirrorOverlay> changed)
    {
        var g = _grab!;
        _grab = null;
        var o = g.Overlay;
        if (OverlayManager.TryWorldPose(o.S, devices, out var world))
        {
            // drop near the other hand: attach
            var other = g.Hand == 0 ? AnchorKind.RightHand : AnchorKind.LeftHand;
            if (o.S.Anchor != other && devices.TryPose(devices.IndexFor(other), out var otherPose)
                && Vector3.Distance(otherPose.Translation, world.Translation) < AttachDistance)
            {
                o.S.Anchor = other;
                o.S.Preset = HandPreset.Custom;
                o.S.Transform = world * VrMath.Invert(otherPose);
                if (Options.Haptics) _input.Haptic(other == AnchorKind.LeftHand ? Hand.Left : Hand.Right, 0.06f, 0.6f);
                Log.Info($"{o.Id} attached to {other}");
            }
        }
        changed(o);
        Log.Info($"Release {o.Id}");
    }

    public void Dispose()
    {
        try { _space.Reset(); } catch { }
        foreach (var l in _lasers) l.Dispose();
    }
}

// desktop source behind an overlay
sealed class DesktopTarget : ILaserTarget
{
    readonly Func<InputOptions> _options;
    (int x, int y) _last = (int.MinValue, 0);
    long _lastMove;

    public MirrorOverlay Overlay { get; }
    public DesktopTarget(MirrorOverlay o, Func<InputOptions> options)
    {
        Overlay = o;
        _options = options;
    }

    public string Id => Overlay.Id;
    public ulong Handle => Overlay.Overlay.Handle;
    public bool AcceptsLaser => Overlay.AppliedVisible && Overlay.AppliedInteractive == true;

    public float AspectHW
    {
        get
        {
            var t = Overlay.Texture;
            var c = Overlay.S.Crop;
            return t.Width > 0 ? t.Height * (c.V1 - c.V0) / (t.Width * (c.U1 - c.U0)) : 0.5625f;
        }
    }
    public AnchorKind Anchor => Overlay.Anchor;
    bool UsePost => Overlay.Source == SourceKind.Window && !_options().GiveFocus;

    bool Map(Vector2 uv, out int x, out int y)
    {
        x = y = 0;
        if (!ScreenMap.SourceRect(Overlay.Source, Overlay.SourceHandle, out var r)) return false;
        var c = Overlay.S.Crop;
        (x, y) = ScreenMap.ToScreen(r, c.U0 + uv.X * (c.U1 - c.U0), c.V0 + uv.Y * (c.V1 - c.V0));
        return true;
    }

    public void Move(Vector2 uv)
    {
        if (!Map(uv, out var x, out var y)) return;
        if ((x, y) == _last || Environment.TickCount64 - _lastMove < 8) return;
        _last = (x, y);
        _lastMove = Environment.TickCount64;
        if (UsePost) InputInjector.PostMouse(Overlay.SourceHandle, x, y, WM_MOUSEMOVE);
        else InputInjector.MoveTo(x, y);
    }

    public void Button(MouseButton b, bool down, Vector2 uv)
    {
        if (!Map(uv, out var x, out var y)) return;
        _last = (x, y);
        if (UsePost)
        {
            var msg = b switch
            {
                MouseButton.Left => down ? WM_LBUTTONDOWN : WM_LBUTTONUP,
                MouseButton.Right => down ? WM_RBUTTONDOWN : WM_RBUTTONUP,
                _ => down ? WM_MBUTTONDOWN : WM_MBUTTONUP,
            };
            InputInjector.PostMouse(Overlay.SourceHandle, x, y, msg, keys: down && b == MouseButton.Left ? 1u : 0u);
            return;
        }
        if (down && Overlay.Source == SourceKind.Window) FocusGuard.Focus(Overlay.SourceHandle);
        InputInjector.Button(b, down, x, y);
    }

    int _wheelAcc;

    public void Scroll(Vector2 delta)
    {
        var d = (int)(delta.Y * 120);
        if (d == 0) return;
        var notch = Overlay.Source == SourceKind.Window ? InputInjector.NotchOnly(Overlay.SourceHandle)
            : _last.x != int.MinValue && InputInjector.NotchOnlyAt(_last.x, _last.y);
        if (notch)
        {
            // whole notches only
            if (Math.Sign(_wheelAcc) != Math.Sign(d)) _wheelAcc = 0;
            _wheelAcc += d;
            if (Math.Abs(_wheelAcc) < 120) return;
            d = _wheelAcc / 120 * 120;
            _wheelAcc -= d;
        }
        if (UsePost && _last.x != int.MinValue) InputInjector.PostMouse(Overlay.SourceHandle, _last.x, _last.y, WM_MOUSEWHEEL, d);
        else InputInjector.Wheel(d, false);
    }

    public void Leave() => _last = (int.MinValue, 0);
}
