using System.Numerics;
using DesktopVRMirror.Contracts;
using Valve.VR;

namespace DesktopVRMirror.Vr;

// per-frame device poses
sealed class Devices
{
    readonly TrackedDevicePose_t[] _poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];

    public uint Left { get; private set; } = OpenVR.k_unTrackedDeviceIndexInvalid;
    public uint Right { get; private set; } = OpenVR.k_unTrackedDeviceIndexInvalid;

    public void Update()
    {
        OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, _poses);
        Left = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
        Right = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
    }

    public bool Valid(uint idx) =>
        idx < _poses.Length && _poses[idx].bDeviceIsConnected && _poses[idx].bPoseIsValid;

    public bool TryPose(uint idx, out Matrix4x4 pose)
    {
        pose = Matrix4x4.Identity;
        if (!Valid(idx)) return false;
        pose = VrMath.FromHmd(_poses[idx].mDeviceToAbsoluteTracking);
        return true;
    }

    public bool TryHmd(out Matrix4x4 pose) => TryPose(OpenVR.k_unTrackedDeviceIndex_Hmd, out pose);

    // device for an anchor, invalid for World
    public uint IndexFor(AnchorKind anchor) => anchor switch
    {
        AnchorKind.Head => OpenVR.k_unTrackedDeviceIndex_Hmd,
        AnchorKind.LeftHand => Left,
        AnchorKind.RightHand => Right,
        _ => OpenVR.k_unTrackedDeviceIndexInvalid,
    };

    public ControllerStatus Controllers => new(Valid(Left), Valid(Right));

    // yaw-only frame at the HMD, on the floor plane
    public bool TryHmdYawFrame(out Matrix4x4 frame, out Vector3 forward)
    {
        frame = Matrix4x4.Identity;
        forward = -Vector3.UnitZ;
        if (!TryHmd(out var hmd)) return false;
        var f = -new Vector3(hmd.M31, 0, hmd.M33);
        if (f.LengthSquared() < 1e-6f) f = -Vector3.UnitZ;
        forward = Vector3.Normalize(f);
        var yaw = MathF.Atan2(-forward.X, -forward.Z);
        frame = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(hmd.M41, 0, hmd.M43);
        return true;
    }
}
