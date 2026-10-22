using System.Numerics;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Vr;

// relative to raw controller pose
static class HandPresets
{
    // left hand values, right is mirrored
    static (Vector3 pos, Vector3 rotDeg, float width) Left(HandPreset p) => p switch
    {
        HandPreset.Watch => (new Vector3(0f, 0.035f, 0.11f), new Vector3(-70f, 0f, 0f), 0.12f),
        HandPreset.Forearm => (new Vector3(0f, 0.035f, 0.24f), new Vector3(-80f, 0f, 0f), 0.2f),
        HandPreset.Palm => (new Vector3(0.1f, 0.05f, 0.03f), new Vector3(0f, 90f, 0f), 0.25f),
        _ => (new Vector3(0f, 0.05f, 0.1f), new Vector3(-60f, 0f, 0f), 0.2f),
    };

    public static (Matrix4x4 transform, float width) For(HandPreset p, AnchorKind hand)
    {
        var (pos, rot, width) = Left(p);
        var m = VrMath.Pose(pos, rot);
        return (hand == AnchorKind.RightHand ? VrMath.MirrorX(m) : m, width);
    }
}
