using System.Numerics;
using Valve.VR;

namespace DesktopVRMirror.Vr;

static class VrMath
{
    const float Deg = 180f / MathF.PI;

    // Numerics row-vector to OpenVR 3x4
    public static HmdMatrix34_t ToHmd(Matrix4x4 m) => new()
    {
        m0 = m.M11, m1 = m.M21, m2 = m.M31, m3 = m.M41,
        m4 = m.M12, m5 = m.M22, m6 = m.M32, m7 = m.M42,
        m8 = m.M13, m9 = m.M23, m10 = m.M33, m11 = m.M43,
    };

    public static Matrix4x4 FromHmd(HmdMatrix34_t h) => new(
        h.m0, h.m4, h.m8, 0,
        h.m1, h.m5, h.m9, 0,
        h.m2, h.m6, h.m10, 0,
        h.m3, h.m7, h.m11, 1);

    public static Matrix4x4 Pose(Vector3 position, Quaternion rotation) =>
        Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    // (pitch X, yaw Y, roll Z) in degrees
    public static Quaternion FromEulerDeg(Vector3 e) =>
        Quaternion.CreateFromYawPitchRoll(e.Y / Deg, e.X / Deg, e.Z / Deg);

    public static Vector3 ToEulerDeg(Quaternion q)
    {
        var m = Matrix4x4.CreateFromQuaternion(q);
        var pitch = MathF.Asin(Math.Clamp(-m.M32, -1f, 1f));
        var yaw = MathF.Atan2(m.M31, m.M33);
        var roll = MathF.Atan2(m.M12, m.M22);
        return new Vector3(pitch, yaw, roll) * Deg;
    }

    public static Matrix4x4 Pose(Vector3 position, Vector3 eulerDeg) => Pose(position, FromEulerDeg(eulerDeg));

    // mirror across the YZ plane
    public static Matrix4x4 MirrorX(Matrix4x4 m)
    {
        Matrix4x4.Decompose(m, out _, out var q, out var p);
        return Pose(new Vector3(-p.X, p.Y, p.Z), new Quaternion(q.X, -q.Y, -q.Z, q.W));
    }

    public static Matrix4x4 Invert(Matrix4x4 m) => Matrix4x4.Invert(m, out var inv) ? inv : Matrix4x4.Identity;
}
