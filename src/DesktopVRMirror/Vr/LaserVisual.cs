using System.Numerics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace DesktopVRMirror.Vr;

// beam + cursor overlays for one hand
sealed class LaserVisual : IDisposable
{
    const int BeamW = 2048, BeamH = 8, CursorSize = 64;
    const float Thickness = 0.004f;

    readonly Overlay _beam, _cursor;
    bool _beamShown, _cursorShown;

    public LaserVisual(string hand, uint beamColor, uint cursorColor)
    {
        _beam = new Overlay($"dvrm.laser.{hand}", $"DesktopVRMirror laser {hand}");
        _cursor = new Overlay($"dvrm.cursor.{hand}", $"DesktopVRMirror cursor {hand}");
        _beam.SortOrder = 200;
        _cursor.SortOrder = 201;
        SetColors(beamColor, cursorColor);
    }

    // 0xRRGGBB
    public void SetColors(uint beamColor, uint cursorColor)
    {
        SetRaw(_beam, BeamTexture(beamColor), BeamW, BeamH);
        SetRaw(_cursor, CursorTexture(cursorColor), CursorSize, CursorSize);
    }

    static void SetRaw(Overlay o, uint[] pixels, int w, int h)
    {
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var err = OpenVR.Overlay.SetOverlayRaw(o.Handle, handle.AddrOfPinnedObject(), (uint)w, (uint)h, 4);
            if (err != EVROverlayError.None) Log.Warn($"SetOverlayRaw: {err}");
        }
        finally { handle.Free(); }
    }

    // RGBA, soft edges across the beam
    static uint[] BeamTexture(uint rgb)
    {
        var px = new uint[BeamW * BeamH];
        for (int y = 0; y < BeamH; y++)
        {
            var edge = 1f - MathF.Abs((y + 0.5f) / BeamH * 2f - 1f);
            for (int x = 0; x < BeamW; x++)
            {
                var along = MathF.Min(1f, (BeamW - x) / (BeamW * 0.3f));
                px[y * BeamW + x] = Rgba(rgb, edge * (0.35f + 0.65f * along));
            }
        }
        return px;
    }

    static uint[] CursorTexture(uint rgb)
    {
        var px = new uint[CursorSize * CursorSize];
        var c = CursorSize / 2f;
        for (int y = 0; y < CursorSize; y++)
        for (int x = 0; x < CursorSize; x++)
        {
            var d = MathF.Sqrt((x + 0.5f - c) * (x + 0.5f - c) + (y + 0.5f - c) * (y + 0.5f - c)) / c;
            var ring = Math.Clamp(1f - MathF.Abs(d - 0.75f) / 0.12f, 0, 1);
            var dot = Math.Clamp((0.3f - d) / 0.08f, 0, 1);
            px[y * CursorSize + x] = Rgba(rgb, MathF.Max(ring, dot));
        }
        return px;
    }

    static uint Rgba(uint rgb, float a)
    {
        uint r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
        return r | (g << 8) | (b << 16) | ((uint)(Math.Clamp(a, 0, 1) * 255) << 24);
    }

    // origin, dir, length; hit for cursor
    public void Show(Vector3 origin, Vector3 dir, float length, Vector3 hmd, Vector3? hit, Vector3 hitNormal, bool pressed)
    {
        length = Math.Clamp(length, 0.05f, 25f);
        var mid = origin + dir * (length / 2f);
        var toEye = hmd - mid;
        var z = toEye - Vector3.Dot(toEye, dir) * dir;
        if (z.LengthSquared() < 1e-6f) z = Vector3.Cross(dir, Vector3.UnitY);
        z = Vector3.Normalize(z);
        var y = Vector3.Normalize(Vector3.Cross(z, dir));
        // texel aspect gives thickness
        OpenVR.Overlay.SetOverlayTexelAspect(_beam.Handle, length * BeamH / (BeamW * Thickness));
        _beam.WidthMeters = length;
        _beam.SetWorldTransform(Basis(dir, y, z, mid));
        if (!_beamShown) { _beam.Visible = true; _beamShown = true; }

        if (hit is { } p) Cursor(p, hitNormal, Math.Clamp(0.012f * Vector3.Distance(origin, p), 0.008f, 0.08f), pressed);
        else HideCursor();
    }

    // touch: cursor only
    public void ShowPoke(Vector3 point, Vector3 normal, bool pressed)
    {
        if (_beamShown) { _beam.Visible = false; _beamShown = false; }
        Cursor(point, normal, 0.01f, pressed);
    }

    void Cursor(Vector3 p, Vector3 normal, float size, bool pressed)
    {
        var n = Vector3.Normalize(normal);
        var up = MathF.Abs(n.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        var cx = Vector3.Normalize(Vector3.Cross(up, n));
        var cy = Vector3.Cross(n, cx);
        _cursor.WidthMeters = size * (pressed ? 0.75f : 1f);
        _cursor.SetWorldTransform(Basis(cx, cy, n, p + n * 0.003f));
        if (!_cursorShown) { _cursor.Visible = true; _cursorShown = true; }
    }

    static Matrix4x4 Basis(Vector3 x, Vector3 y, Vector3 z, Vector3 t) =>
        new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, t.X, t.Y, t.Z, 1);

    void HideCursor()
    {
        if (!_cursorShown) return;
        _cursor.Visible = false;
        _cursorShown = false;
    }

    public void Hide()
    {
        HideCursor();
        if (!_beamShown) return;
        _beam.Visible = false;
        _beamShown = false;
    }

    public void Dispose()
    {
        _beam.Dispose();
        _cursor.Dispose();
    }
}
