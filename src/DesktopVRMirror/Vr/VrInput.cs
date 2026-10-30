using System.Numerics;
using System.Runtime.InteropServices;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using Valve.VR;

namespace DesktopVRMirror.Vr;

enum Hand { Left = 0, Right = 1 }

struct ButtonState
{
    public bool Down, Pressed, Released;
}

struct HandInput
{
    public bool PoseValid;
    public Matrix4x4 Pose;
    public ButtonState Click, Grip, Alt, Mid, StickClick, Space;
    public Vector2 Stick;
    public uint Device;
}

// SteamVR Input: main + window_grab sets
sealed class VrInput
{
    static readonly uint DigitalSize = (uint)Marshal.SizeOf<InputDigitalActionData_t>();
    static readonly uint AnalogSize = (uint)Marshal.SizeOf<InputAnalogActionData_t>();
    static readonly uint PoseSize = (uint)Marshal.SizeOf<InputPoseActionData_t>();
    static readonly uint SetSize = (uint)Marshal.SizeOf<VRActiveActionSet_t>();

    readonly ulong _main, _grab, _space;
    readonly ulong[] _pointers = new ulong[3];
    readonly ulong _haptic;
    readonly ulong[] _mainBtn = new ulong[5], _grabBtn = new ulong[5];
    readonly ulong _scroll, _gStick;
    readonly ulong[] _hands = new ulong[2];
    readonly bool[,] _prev = new bool[2, 6];

    // SteamVR action to app action
    public static readonly (string Name, string ActionId)[] HotkeyMap =
    {
        ("hk_face_all", "windows.faceAll"),
        ("hk_face_pointed", "selected.faceMe"),
        ("hk_hide_all", "windows.hideAll"),
        ("hk_interact", "input.interact"),
        ("hk_click_through_all", "windows.clickThroughAll"),
        ("hk_lock_all", "windows.lockAll"),
        ("hk_recenter", "windows.recenter"),
        ("hk_grid", "windows.grid"),
        ("hk_keyboard", "keyboard.toggle"),
        ("hk_watch", "watch.toggle"),
        ("hk_next_layout", "layouts.next"),
        ("hk_media_play", "media.playPause"),
        ("hk_media_next", "media.next"),
        ("hk_media_prev", "media.previous"),
        ("hk_reset_pointed", "windows.resetSelected"),
        ("hk_reset_all", "windows.resetAll"),
        ("hk_undo_reset", "windows.undoReset"),
        ("hk_arrange", "windows.arrange"),
        ("hk_lock_pointed", "selected.lock"),
        ("hk_click_through_pointed", "selected.clickThrough"),
        ("hk_to_hand", "selected.toHand"),
        ("hk_close_pointed", "selected.close"),
        ("hk_keyboard_reset", "keyboard.reset"),
        ("hk_dictation", "voice.toggle"),
        ("hk_space_reset", "space.reset"),
        ("hk_space_toggle", "space.toggle"),
        ("hk_watch_lock", "watch.lock"),
        ("hk_dismiss", "notify.dismissAll"),
        ("hk_admin", "input.elevated"),
        ("hk_media_stop", "media.stopAll"),
        ("hk_settings", "app.settings"),
        ("hk_slime_yaw", "slime.resetYaw"),
        ("hk_slime_full", "slime.resetFull"),
        ("hk_slime_mounting", "slime.resetMounting"),
        ("hk_slime_pause", "slime.pause"),
        ("hk_slime_tracking", "slime.tracking"),
    };
    readonly ulong[] _hotkeys = new ulong[HotkeyMap.Length];
    readonly bool[] _hotPrev = new bool[HotkeyMap.Length];
    public List<string> HotkeysPressed { get; } = new();

    public HandInput[] Hands { get; } = new HandInput[2];
    public bool Blocking { get; private set; }
    public bool Ready { get; }

    public VrInput()
    {
        var path = Path.Combine(Paths.AppDir, "input", "actions.json");
        var err = OpenVR.Input.SetActionManifestPath(path);
        if (err != EVRInputError.None)
        {
            Log.Error($"SetActionManifestPath {path}: {err}");
            return;
        }
        var input = OpenVR.Input;
        input.GetActionSetHandle("/actions/main", ref _main);
        input.GetActionSetHandle("/actions/window_grab", ref _grab);
        input.GetActionHandle("/actions/main/in/space_drag", ref _space);
        input.GetActionHandle("/actions/main/in/pointer", ref _pointers[0]);
        input.GetActionHandle("/actions/main/in/pointer_raw", ref _pointers[1]);
        input.GetActionHandle("/actions/main/in/pointer_aim", ref _pointers[2]);
        input.GetActionHandle("/actions/main/out/haptic", ref _haptic);
        input.GetActionHandle("/actions/main/in/scroll", ref _scroll);
        input.GetActionHandle("/actions/window_grab/in/g_stick", ref _gStick);
        string[] names = { "click", "grip", "alt", "mid", "stickclick" };
        for (int i = 0; i < names.Length; i++)
        {
            input.GetActionHandle($"/actions/main/in/{names[i]}", ref _mainBtn[i]);
            input.GetActionHandle($"/actions/window_grab/in/g_{names[i]}", ref _grabBtn[i]);
        }
        for (int i = 0; i < HotkeyMap.Length; i++)
            input.GetActionHandle($"/actions/main/in/{HotkeyMap[i].Name}", ref _hotkeys[i]);
        input.GetInputSourceHandle("/user/hand/left", ref _hands[0]);
        input.GetInputSourceHandle("/user/hand/right", ref _hands[1]);
        Ready = true;
        Log.Info("SteamVR Input ready");
    }

    // blocking: window_grab set with overlay priority
    readonly Dictionary<uint, bool> _isHand = new();

    // hand tracking shows up as a controller with a hand model
    bool IsHandTracking(uint device)
    {
        if (device == OpenVR.k_unTrackedDeviceIndexInvalid) return true;
        if (_isHand.TryGetValue(device, out var v)) return v;
        var sb = new System.Text.StringBuilder(256);
        var err = ETrackedPropertyError.TrackedProp_Success;
        string Prop(ETrackedDeviceProperty p)
        {
            sb.Clear();
            OpenVR.System.GetStringTrackedDeviceProperty(device, p, sb, 256, ref err);
            return err == ETrackedPropertyError.TrackedProp_Success ? sb.ToString() : "";
        }
        var type = Prop(ETrackedDeviceProperty.Prop_ControllerType_String);
        var model = Prop(ETrackedDeviceProperty.Prop_ModelNumber_String);
        var render = Prop(ETrackedDeviceProperty.Prop_RenderModelName_String);
        v = $"{type} {model} {render}".Contains("hand", StringComparison.OrdinalIgnoreCase);
        _isHand[device] = v;
        Log.Info($"Input device {device}: type={type} model={model} render={render} hand={v}");
        return v;
    }

    // device roles change when tracking switches
    public void ResetDeviceCache() => _isHand.Clear();

    // blocked per hand
    public bool[] BlockingHand { get; } = new bool[2];

    public void Update(bool[] block, PointerPose poseSource, float pitchDeg, float yawDeg, bool controllersOnly = true)
    {
        if (!Ready) return;
        BlockingHand[0] = block[0];
        BlockingHand[1] = block[1];
        Blocking = block[0] || block[1];
        var sets = new List<VRActiveActionSet_t>(3) { new() { ulActionSet = _main } };
        // grab set only on that controller
        for (int h = 0; h < 2; h++)
            if (block[h]) sets.Add(new VRActiveActionSet_t { ulActionSet = _grab, ulRestrictedToDevice = _hands[h], nPriority = OpenVR.k_nActionSetOverlayGlobalPriorityMin });
        OpenVR.Input.UpdateActionState(sets.ToArray(), SetSize);
        ReadHotkeys();

        var pointer = _pointers[(int)poseSource];
        // yaw mirrored for the left hand
        var pitch = Matrix4x4.CreateRotationX(pitchDeg * MathF.PI / 180f);
        var tilts = new[] { pitch * Matrix4x4.CreateRotationY(-yawDeg * MathF.PI / 180f), pitch * Matrix4x4.CreateRotationY(yawDeg * MathF.PI / 180f) };
        for (int h = 0; h < 2; h++)
        {
            ref var hi = ref Hands[h];
            var pose = new InputPoseActionData_t();
            OpenVR.Input.GetPoseActionDataRelativeToNow(pointer, ETrackingUniverseOrigin.TrackingUniverseStanding, 0, ref pose, PoseSize, _hands[h]);
            hi.PoseValid = pose.bActive && pose.pose.bPoseIsValid;
            if (hi.PoseValid) hi.Pose = tilts[h] * VrMath.FromHmd(pose.pose.mDeviceToAbsoluteTracking);
            hi.Device = OpenVR.k_unTrackedDeviceIndexInvalid;
            if (pose.bActive)
            {
                var info = new InputOriginInfo_t();
                if (OpenVR.Input.GetOriginTrackedDeviceInfo(pose.activeOrigin, ref info, (uint)Marshal.SizeOf<InputOriginInfo_t>()) == EVRInputError.None)
                    hi.Device = info.trackedDeviceIndex;
            }

            var btns = block[h] ? _grabBtn : _mainBtn;
            hi.Click = Read(btns[0], h, 0);
            hi.Grip = Read(btns[1], h, 1);
            hi.Alt = Read(btns[2], h, 2);
            hi.Mid = Read(btns[3], h, 3);
            hi.StickClick = Read(btns[4], h, 4);
            hi.Space = Read(_space, h, 5);
            TraceSpace(h);

            var a = new InputAnalogActionData_t();
            OpenVR.Input.GetAnalogActionData(block[h] ? _gStick : _scroll, ref a, AnalogSize, _hands[h]);
            hi.Stick = a.bActive ? new Vector2(a.x, a.y) : Vector2.Zero;

            if (controllersOnly && pose.bActive && IsHandTracking(hi.Device))
            {
                hi.PoseValid = false;
                hi.Click = hi.Grip = hi.Alt = hi.Mid = hi.StickClick = hi.Space = default;
                hi.Stick = Vector2.Zero;
            }
        }
    }

    readonly bool?[] _spaceActive = new bool?[2];

    // log binding changes
    void TraceSpace(int hand)
    {
        var d = new InputDigitalActionData_t();
        OpenVR.Input.GetDigitalActionData(_space, ref d, DigitalSize, _hands[hand]);
        if (_spaceActive[hand] == d.bActive) return;
        _spaceActive[hand] = d.bActive;
        var origins = new ulong[16];
        OpenVR.Input.GetActionOrigins(_main, _space, origins);
        var sb = new System.Text.StringBuilder(128);
        var names = new List<string>();
        foreach (var o in origins)
        {
            if (o == 0) continue;
            sb.Clear();
            OpenVR.Input.GetOriginLocalizedName(o, sb, 128, -1);
            names.Add(sb.ToString());
        }
        Log.Info($"Space action hand {hand}: active={d.bActive}, origins [{string.Join(", ", names)}]");
    }

    // rising edge, any hand
    void ReadHotkeys()
    {
        HotkeysPressed.Clear();
        for (int i = 0; i < _hotkeys.Length; i++)
        {
            var d = new InputDigitalActionData_t();
            OpenVR.Input.GetDigitalActionData(_hotkeys[i], ref d, DigitalSize, OpenVR.k_ulInvalidInputValueHandle);
            var down = d.bActive && d.bState;
            if (down && !_hotPrev[i]) HotkeysPressed.Add(HotkeyMap[i].ActionId);
            _hotPrev[i] = down;
        }
    }

    ButtonState Read(ulong action, int hand, int idx)
    {
        var d = new InputDigitalActionData_t();
        OpenVR.Input.GetDigitalActionData(action, ref d, DigitalSize, _hands[hand]);
        var down = d.bActive && d.bState;
        var prev = _prev[hand, idx];
        _prev[hand, idx] = down;
        return new ButtonState { Down = down, Pressed = down && !prev, Released = !down && prev };
    }

    public void Haptic(Hand hand, float seconds = 0.02f, float amplitude = 0.3f)
    {
        if (Ready) OpenVR.Input.TriggerHapticVibrationAction(_haptic, 0, seconds, 200, amplitude, _hands[(int)hand]);
    }
}
