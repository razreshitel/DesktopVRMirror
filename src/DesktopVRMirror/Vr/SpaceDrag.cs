using System.Numerics;
using Valve.VR;

namespace DesktopVRMirror.Vr;

// playspace drag, OVR Advanced Settings style
sealed class SpaceDrag
{
    readonly TrackedDevicePose_t[] _raw = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
    HmdMatrix34_t _zero0;
    Vector3 _hand0, _last;
    double _since;

    public int Hand { get; private set; } = -1;
    public bool Offset { get; private set; }

    // hand 0 left, 1 right
    public void Begin(int hand, double now)
    {
        Hand = -1;
        if (!TryHand(hand, out _hand0))
        {
            Log.Warn($"Space drag: no raw pose for hand {hand}");
            return;
        }
        var setup = OpenVR.ChaperoneSetup;
        if (setup == null)
        {
            Log.Warn("Space drag: no ChaperoneSetup");
            return;
        }
        // load live into working
        if (!Offset) setup.RevertWorkingCopy();
        if (!setup.GetWorkingStandingZeroPoseToRawTrackingPose(ref _zero0))
        {
            Log.Warn("Space drag: zero pose unavailable");
            return;
        }
        Log.Info($"Space drag start hand {hand}, zero ({_zero0.m3:0.##}, {_zero0.m7:0.##}, {_zero0.m11:0.##})");
        Hand = hand;
        _last = _hand0;
        _since = now;
    }

    // short and still: a tap
    public bool End(double now)
    {
        if (Hand < 0) return false;
        Hand = -1;
        return now - _since < 0.3 && Vector3.Distance(_last, _hand0) < 0.03f;
    }

    public void Update()
    {
        if (Hand < 0 || !TryHand(Hand, out var p)) return;
        _last = p;
        var d = p - _hand0;
        if (!Offset && d.Length() < 0.005f) return;
        var m = _zero0;
        m.m3 += d.X;
        m.m7 += d.Y;
        m.m11 += d.Z;
        OpenVR.ChaperoneSetup.SetWorkingStandingZeroPoseToRawTrackingPose(ref m);
        OpenVR.ChaperoneSetup.ShowWorkingSetPreview();
        Offset = true;
    }

    // back to the saved playspace
    public void Reset()
    {
        Hand = -1;
        if (!Offset || OpenVR.ChaperoneSetup == null) return;
        OpenVR.ChaperoneSetup.HideWorkingSetPreview();
        OpenVR.ChaperoneSetup.RevertWorkingCopy();
        Offset = false;
        Log.Info("Space drag reset");
    }

    bool TryHand(int hand, out Vector3 pos)
    {
        pos = default;
        var idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
        if (idx >= _raw.Length) return false;
        OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, _raw);
        var r = _raw[idx];
        if (!r.bDeviceIsConnected || !r.bPoseIsValid) return false;
        pos = new Vector3(r.mDeviceToAbsoluteTracking.m3, r.mDeviceToAbsoluteTracking.m7, r.mDeviceToAbsoluteTracking.m11);
        return true;
    }
}
