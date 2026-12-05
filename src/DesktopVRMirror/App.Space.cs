using System.Numerics;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Vr;
using Valve.VR;

namespace DesktopVRMirror;

// world poses follow the room
sealed partial class App
{
    // standing moves on space drag and its reset, raw tracking does not
    void KeepWorldInRoom()
    {
        var now = VrMath.FromHmd(OpenVR.System.GetRawZeroPoseToStandingAbsoluteTrackingPose());
        if (now.M11 == 0 && now.M22 == 0 && now.M33 == 0) return;
        var s = _settings.Value;
        if (s.WorldFrame is not { Length: 16 } f)
        {
            s.WorldFrame = ToArray(now);
            _settings.MarkDirty();
            return;
        }
        var was = FromArray(f);
        if (Same(was, now)) return;
        var delta = VrMath.Invert(was) * now;
        if (delta.Translation.Length() > 0.05f) Log.Info($"World frame moved {delta.Translation.Length():0.00} m, windows kept in the room");

        void Shift(OverlaySettings os)
        {
            if (os.Anchor == AnchorKind.World) os.Transform = os.Transform * delta;
        }
        foreach (var os in s.Monitors.Values) Shift(os);
        foreach (var os in s.Windows.Values) Shift(os);
        foreach (var l in s.Layouts)
        {
            foreach (var os in l.Monitors.Values) Shift(os);
            foreach (var os in l.Windows.Values) Shift(os);
        }
        if (s.SpaceOrigin is { Length: 3 } o)
        {
            var frame = Matrix4x4.CreateRotationY(o[0]) * Matrix4x4.CreateTranslation(o[1], 0, o[2]) * delta;
            Matrix4x4.Decompose(frame, out _, out var q, out var p);
            s.SpaceOrigin = new[] { VrMath.ToEulerDeg(q).Y * MathF.PI / 180f, p.X, p.Z };
        }
        var k = s.Keyboard;
        if (k.PositionSaved)
        {
            var kw = VrMath.Pose(k.Position, k.RotationDeg) * delta;
            Matrix4x4.Decompose(kw, out _, out var kq, out var kp);
            s.Keyboard = k with { Position = kp, RotationDeg = VrMath.ToEulerDeg(kq) };
        }
        _keyboard?.Shift(delta);
        _overlays?.MarkAllDirty();
        s.WorldFrame = ToArray(now);
        _settings.MarkDirty();
    }

    static bool Same(Matrix4x4 a, Matrix4x4 b)
    {
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                if (MathF.Abs(a[i, j] - b[i, j]) > 1e-5f) return false;
        return true;
    }

    static float[] ToArray(Matrix4x4 m)
    {
        var r = new float[16];
        for (int i = 0; i < 16; i++) r[i] = m[i / 4, i % 4];
        return r;
    }

    static Matrix4x4 FromArray(float[] a)
    {
        var m = new Matrix4x4();
        for (int i = 0; i < 16; i++) m[i / 4, i % 4] = a[i];
        return m;
    }
}
