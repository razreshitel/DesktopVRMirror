using System.Numerics;
using System.Text;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

// math checks without VR
static class SelfTest
{
    public static int Run(string outFile)
    {
        var sb = new StringBuilder();
        int fails = 0;
        void Check(string name, bool ok)
        {
            sb.AppendLine($"{(ok ? "ok  " : "FAIL")} {name}");
            if (!ok) fails++;
        }
        static bool Near(Vector3 a, Vector3 b, float eps = 0.01f) => Vector3.Distance(a, b) < eps;

        foreach (var e in new[] { new Vector3(10, 20, 30), new Vector3(-70, 0, 0), new Vector3(0, 90, 0), new Vector3(45, -120, 15) })
            Check($"euler roundtrip {e}", Near(VrMath.ToEulerDeg(VrMath.FromEulerDeg(e)), e, 0.05f));

        var m = VrMath.Pose(new Vector3(1, 2, 3), new Vector3(10, 20, 30));
        var h = VrMath.FromHmd(VrMath.ToHmd(m));
        Check("hmd matrix roundtrip", Near(h.Translation, m.Translation) && Near(new Vector3(h.M31, h.M32, h.M33), new Vector3(m.M31, m.M32, m.M33)));

        var mm = VrMath.MirrorX(VrMath.MirrorX(m));
        Check("mirror twice is identity", Near(mm.Translation, m.Translation) && Near(new Vector3(mm.M11, mm.M12, mm.M13), new Vector3(m.M11, m.M12, m.M13)));

        var mirrored = VrMath.MirrorX(m);
        var axisZ = new Vector3(m.M31, m.M32, m.M33);
        var axisZm = new Vector3(mirrored.M31, mirrored.M32, mirrored.M33);
        Check("mirror flips normal X", Near(axisZm, new Vector3(-axisZ.X, axisZ.Y, axisZ.Z)));

        var (watch, _) = HandPresets.For(HandPreset.Watch, AnchorKind.LeftHand);
        var n = Vector3.Normalize(new Vector3(watch.M31, watch.M32, watch.M33));
        Check($"watch faces up-ish {n}", n.Y > 0.8f);

        var os = new OverlaySettings { Transform = m };
        Check("settings transform roundtrip", Near(os.Transform.Translation, m.Translation) && Near(new Vector3(os.Transform.M31, os.Transform.M32, os.Transform.M33), axisZ));

        // recenter delta keeps relative layout
        var prev = Matrix4x4.Identity;
        var next = Matrix4x4.CreateRotationY(1.2f) * Matrix4x4.CreateTranslation(2, 0, -1);
        var delta = VrMath.Invert(prev) * next;
        var a = Matrix4x4.CreateTranslation(0, 1.4f, -2f) * delta;
        Check("recenter moves front to new frame", Near(a.Translation, Vector3.Transform(new Vector3(0, 1.4f, -2f), next)));

        File.WriteAllText(outFile, sb.ToString());
        return fails;
    }
}
