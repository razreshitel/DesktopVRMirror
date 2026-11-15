using System.Numerics;
using System.Text;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

// math checks without VR
static class SelfTest
{
    // live: ray into an overlay's top-left quadrant
    public static void UvProbe(IEnumerable<MirrorOverlay> overlays)
    {
        foreach (var o in overlays)
        {
            if (!o.AppliedVisible || o.Texture.Width == 0) continue;
            var world = o.Grid ?? o.S.Transform;
            if (o.Anchor != AnchorKind.World) continue;
            var w = o.S.Width;
            var h = w * o.Texture.Height / o.Texture.Width;
            var local = new Vector3(-w / 4f, h / 4f, 0);
            var target = Vector3.Transform(local, world);
            var normal = Vector3.Normalize(new Vector3(world.M31, world.M32, world.M33));
            var src = target + normal * 1f;
            var p = new Valve.VR.VROverlayIntersectionParams_t
            {
                vSource = new Valve.VR.HmdVector3_t { v0 = src.X, v1 = src.Y, v2 = src.Z },
                vDirection = new Valve.VR.HmdVector3_t { v0 = -normal.X, v1 = -normal.Y, v2 = -normal.Z },
                eOrigin = Valve.VR.ETrackingUniverseOrigin.TrackingUniverseStanding,
            };
            var r = new Valve.VR.VROverlayIntersectionResults_t();
            var ok = Valve.VR.OpenVR.Overlay.ComputeOverlayIntersection(o.Overlay.Handle, ref p, ref r);
            Log.Info($"UvProbe {o.Id}: hit={ok} raw uv=({r.vUVs.v0:0.###},{r.vUVs.v1:0.###}) expect top-left quarter");
        }
    }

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

        // settings roundtrip
        var st = new Settings
        {
            Watch = WatchSettings.Default with { Locked = false, Offset = new Vector3(0.01f, 0.02f, 0.03f), RotationDeg = new Vector3(5, 6, 7) },
            Keyboard = KeyboardSettings.Default with { Position = new Vector3(1, 2, 3), PositionSaved = true, Output = KeyboardOutput.VrcChatbox },
            Monitor = MonitorSettings.Default with { AdbPath = "C:\adb" },
            Input = InputOptions.Default with { ElevatedOnStart = true, GazeOnly = true, GazeConeDeg = 45f, SpaceDrag = true },
        };
        st.Watch = st.Watch with { TouchPress = true };
        var back = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(st, SettingsStore.Json), SettingsStore.Json)!;
        Check("watch locked survives save", back.Watch.Locked == false);
        Check($"watch offset survives save {back.Watch.Offset}", Near(back.Watch.Offset, st.Watch.Offset, 1e-4f) && Near(back.Watch.RotationDeg, st.Watch.RotationDeg, 1e-3f));
        Check($"keyboard position survives save {back.Keyboard.Position}", Near(back.Keyboard.Position, new Vector3(1, 2, 3), 1e-4f) && back.Keyboard.PositionSaved);

        Check("chatbox mode survives save", back.Keyboard.Output == KeyboardOutput.VrcChatbox && back.Monitor.AdbPath == "C:\adb" && back.Watch.TouchPress);
        Check("admin autostart survives save", back.Input.ElevatedOnStart);
        Check("gaze option survives save", back.Input.GazeOnly && back.Input.GazeConeDeg == 45f && back.Input.SpaceDrag);

        // view cone, hmd looks down -Z
        var head = Matrix4x4.CreateRotationY(0.5f) * Matrix4x4.CreateTranslation(0, 1.6f, 0);
        Vector3 Ahead(float deg) => Vector3.Transform(new Vector3(MathF.Sin(deg * MathF.PI / 180f), 0, -MathF.Cos(deg * MathF.PI / 180f)) * 2f, head);
        Check("gaze cone", Interaction.InGaze(head, Ahead(0), 60) && Interaction.InGaze(head, Ahead(25), 60)
            && !Interaction.InGaze(head, Ahead(40), 60) && !Interaction.InGaze(head, Ahead(180), 60));

        // grab turn by distance
        foreach (var (z, want) in new[] { (0.3f, 10f), (1.5f, 12.5f), (3f, 15f) })
        {
            var s0 = Matrix4x4.CreateTranslation(0, 0, -z);
            var c0 = Matrix4x4.CreateTranslation(0.1f, 0, 0);
            var c1 = Matrix4x4.CreateRotationY(10f * MathF.PI / 180f) * c0;
            var rigid = s0 * VrMath.Invert(c0) * c1;
            var s1 = Interaction.ExtraTurn(rigid, c0, c1);
            var deg = MathF.Acos(Math.Clamp(Vector3.Dot(new Vector3(s1.M31, s1.M32, s1.M33), Vector3.UnitZ), -1f, 1f)) * 180f / MathF.PI;
            Check($"grab turn {z}m {deg:F1} deg", MathF.Abs(deg - want) < 0.2f && Near(s1.Translation, rigid.Translation, 1e-4f));
        }

        // watch grid grows from top-left
        foreach (var hand in new[] { AnchorKind.LeftHand, AnchorKind.RightHand })
        {
            var w0 = WatchSettings.Default with { Hand = hand, Offset = new Vector3(0.01f, 0.02f, 0), RotationDeg = new Vector3(10, 20, 30) };
            var w1 = WatchOverlay.KeepTopLeft(w0, w0 with { Cols = 5, Rows = 4, WidthMeters = 0.2f });
            Vector3 Tl(WatchSettings w)
            {
                var t = VrMath.Pose(w.Offset, w.RotationDeg);
                return Vector3.Transform(WatchOverlay.GridTopLeft(w), w.Hand == AnchorKind.RightHand ? VrMath.MirrorX(t) : t);
            }
            Check($"watch top-left kept {hand}", Near(Tl(w0), Tl(w1), 1e-4f));
        }

        // OSC: address, tags, string, 4-byte aligned
        var osc = Input.VrcOsc.Encode("/chatbox/input", "hi", true, false);
        Check($"osc chatbox bytes {osc.Length}", osc.Length == 28 && Encoding.ASCII.GetString(osc, 16, 4) == ",sTF" && osc[24] == (byte)'h' && osc.Length % 4 == 0);

        // XSO base64 picture
        using (var bmp = new System.Drawing.Bitmap(300, 150))
        using (var ms = new MemoryStream())
        {
            bmp.SetPixel(0, 0, System.Drawing.Color.FromArgb(255, 10, 20, 30));
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            var json = $"{{\"messageType\":1,\"title\":\"t\",\"content\":\"c\",\"useBase64Icon\":true,\"icon\":\"{Convert.ToBase64String(ms.ToArray())}\",\"sourceApp\":\"x\"}}";
            var toast = Notify.XsoCompatUdpServer.Parse(Encoding.UTF8.GetBytes(json));
            var img = toast?.Image;
            Check($"xso base64 icon {img?.Width}x{img?.Height}", img is { Width: 128, Height: 64 } && img.Rgba.Length == 128 * 64 * 4);
        }

        // blank frame detector
        try
        {
            using var dev = new Gfx.D3DDevice(0);
            using var check = new Capture.FrameCheck(dev.Device, dev.Context);
            bool Empty(byte alpha)
            {
                var px = new byte[64 * 64 * 4];
                for (int i = 3; i < px.Length; i += 4) px[i] = alpha;
                var h = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    using var tex = dev.Device.CreateTexture2D(new Vortice.Direct3D11.Texture2DDescription
                    {
                        Width = 64, Height = 64, MipLevels = 1, ArraySize = 1,
                        Format = Vortice.DXGI.Format.B8G8R8A8_UNorm,
                        SampleDescription = new Vortice.DXGI.SampleDescription(1, 0),
                        BindFlags = Vortice.Direct3D11.BindFlags.ShaderResource,
                    }, new Vortice.Direct3D11.SubresourceData(h.AddrOfPinnedObject(), 64 * 4));
                    return check.IsEmpty(tex, 64, 64);
                }
                finally { h.Free(); }
            }
            Check("blank frame detected", Empty(0) && !Empty(255));
        }
        catch (Exception ex) { Check($"blank frame check: {ex.Message}", false); }
        sb.AppendLine($"info virtual screen {Input.Native.GetSystemMetrics(76)},{Input.Native.GetSystemMetrics(77)} {Input.Native.GetSystemMetrics(78)}x{Input.Native.GetSystemMetrics(79)}");
        sb.AppendLine($"info adb: {Monitor.AdbBattery.Find(null) ?? "not found"}");

        File.WriteAllText(outFile, sb.ToString());
        return fails;
    }
}
