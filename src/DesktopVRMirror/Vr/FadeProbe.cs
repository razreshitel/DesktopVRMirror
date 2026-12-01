using System.Numerics;
using System.Text;
using DesktopVRMirror.Gfx;
using Valve.VR;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Vr;

// overlay opacity vs distance, from the eye mirror
static class FadeProbe
{
    const int Px = 2048, Probe = 9;
    const float Width = 0.6f;
    static readonly float[] Distances = { 0.7f, 1.5f, 3f, 6f, 10f };

    public static string Run(string[] variants)
    {
        if (!OpenVrRuntime.CanConnect(out var why)) return why;
        var err = EVRInitError.None;
        OpenVR.Init(ref err, EVRApplicationType.VRApplication_Overlay);
        if (err != EVRInitError.None) return $"OpenVR init: {err}";
        var sb = new StringBuilder();
        IntPtr srv = IntPtr.Zero;
        try
        {
            using var dev = new D3DDevice(0);
            var me = OpenVR.Compositor.GetMirrorTextureD3D11(EVREye.Eye_Left, dev.Device.NativePointer, ref srv);
            if (me != EVRCompositorError.None) return $"mirror: {me}";
            var view = new ID3D11ShaderResourceView(srv);
            GC.SuppressFinalize(view);
            using var res = view.Resource;
            using var mirror = res.QueryInterface<ID3D11Texture2D>();
            var md = mirror.Description;
            float l = 0, r = 0, t = 0, b = 0;
            OpenVR.System.GetProjectionRaw(EVREye.Eye_Left, ref l, ref r, ref t, ref b);
            var cx = (int)(-l / (r - l) * md.Width);
            var cy = (int)(-t / (b - t) * md.Height);
            sb.AppendLine($"runtime {OpenVR.System.GetRuntimeVersion()}, mirror {md.Width}x{md.Height} {md.Format}, center {cx},{cy}");
            var sd = md;
            sd.Width = sd.Height = Probe;
            sd.MipLevels = 1;
            sd.ArraySize = 1;
            sd.SampleDescription = new SampleDescription(1, 0);
            sd.Usage = ResourceUsage.Staging;
            sd.BindFlags = BindFlags.None;
            sd.CPUAccessFlags = CpuAccessFlags.Read;
            sd.MiscFlags = ResourceOptionFlags.None;
            using var stage = dev.Device.CreateTexture2D(sd);

            ulong h = 0;
            Overlay.Check(OpenVR.Overlay.CreateOverlay("dvrm.fadeprobe", "DesktopVRMirror fade probe", ref h), "CreateOverlay");
            OpenVR.Overlay.SetOverlaySortOrder(h, 1000);
            using var texW = Solid(dev, 255, Format.B8G8R8A8_UNorm, false);
            using var texK = Solid(dev, 0, Format.B8G8R8A8_UNorm, false);
            using var texWr = Solid(dev, 255, Format.R8G8B8A8_UNorm, false);
            using var texKr = Solid(dev, 0, Format.R8G8B8A8_UNorm, false);
            using var texWm = Solid(dev, 255, Format.B8G8R8A8_UNorm, true);
            using var texKm = Solid(dev, 0, Format.B8G8R8A8_UNorm, true);
            try
            {
                foreach (var v in variants)
                {
                    OpenVR.Overlay.SetOverlayFlag(h, VROverlayFlags.IgnoreTextureAlpha, v == "ignorealpha");
                    OpenVR.Overlay.SetOverlayFlag(h, VROverlayFlags.IsPremultiplied, v == "premul");
                    var line = new StringBuilder($"{v,-12}");
                    foreach (var d in Distances)
                    {
                        OpenVR.Overlay.SetOverlayWidthInMeters(h, Width);
                        var m = VrMath.ToHmd(Matrix4x4.CreateTranslation(0, 0, -d));
                        if (v.StartsWith("world")) World(h, d);
                        else OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(h, OpenVR.k_unTrackedDeviceIndex_Hmd, ref m);
                        OpenVR.Overlay.ShowOverlay(h);
                        float sum = 0;
                        for (int rep = 0; rep < 2; rep++)
                        {
                            Set(h, v, true, v == "mips" ? texWm : texW, texWr);
                            var w = Read(dev, mirror, stage, md.Format, cx, cy);
                            Set(h, v, false, v == "mips" ? texKm : texK, texKr);
                            var k = Read(dev, mirror, stage, md.Format, cx, cy);
                            sum += w - k;
                        }
                        line.Append($"  {d:0.0}m a={sum / 2:0.00}");
                    }
                    OpenVR.Overlay.HideOverlay(h);
                    sb.AppendLine(line.ToString());
                }
            }
            finally { OpenVR.Overlay.DestroyOverlay(h); }
        }
        catch (Exception ex) { sb.AppendLine(ex.ToString()); }
        finally
        {
            if (srv != IntPtr.Zero) OpenVR.Compositor.ReleaseMirrorTextureD3D11(srv);
            OpenVR.Shutdown();
        }
        return sb.ToString();
    }

    // read or set an int setting
    public static string Setting(string section, string key, string? value)
    {
        var err = EVRInitError.None;
        OpenVR.Init(ref err, EVRApplicationType.VRApplication_Utility);
        if (err != EVRInitError.None) return $"OpenVR init: {err}";
        try
        {
            var se = EVRSettingsError.None;
            var real = value?.Contains('.') == true || key.Contains("bias", StringComparison.OrdinalIgnoreCase);
            string Get() => real ? OpenVR.Settings.GetFloat(section, key, ref se).ToString(System.Globalization.CultureInfo.InvariantCulture) : OpenVR.Settings.GetInt32(section, key, ref se).ToString();
            var s = $"{section}/{key} = {Get()} ({se})";
            if (value != null)
            {
                if (real) OpenVR.Settings.SetFloat(section, key, float.Parse(value, System.Globalization.CultureInfo.InvariantCulture), ref se);
                else OpenVR.Settings.SetInt32(section, key, int.Parse(value), ref se);
                s += $" -> {Get()} ({se})";
            }
            return s;
        }
        finally { OpenVR.Shutdown(); }
    }

    // fixed in space, ahead now
    static void World(ulong h, float d)
    {
        var poses = new TrackedDevicePose_t[1];
        OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
        var head = VrMath.FromHmd(poses[0].mDeviceToAbsoluteTracking);
        var m = VrMath.ToHmd(Matrix4x4.CreateTranslation(0, 0, -d) * head);
        OpenVR.Overlay.SetOverlayTransformAbsolute(h, ETrackingUniverseOrigin.TrackingUniverseStanding, ref m);
    }

    static ID3D11Texture2D Solid(D3DDevice dev, byte v, Format f, bool mips)
    {
        var px = new byte[Px * Px * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = v; px[i + 3] = 255; }
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            var tex = dev.Device.CreateTexture2D(new Texture2DDescription
            {
                Width = Px, Height = Px, MipLevels = mips ? 0u : 1u, ArraySize = 1, Format = f,
                SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
                MiscFlags = ResourceOptionFlags.Shared | (mips ? ResourceOptionFlags.GenerateMips : 0),
            });
            dev.Context.UpdateSubresource(tex, 0, null, pin.AddrOfPinnedObject(), Px * 4, 0);
            if (mips)
            {
                using var srv = dev.Device.CreateShaderResourceView(tex);
                dev.Context.GenerateMips(srv);
            }
            dev.Context.Flush();
            return tex;
        }
        finally { pin.Free(); }
    }

    static void Set(ulong h, string v, bool white, ID3D11Texture2D bgra, ID3D11Texture2D rgba)
    {
        if (v == "raw")
        {
            var px = new byte[Px * Px * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = (byte)(white ? 255 : 0); px[i + 3] = 255; }
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { OpenVR.Overlay.SetOverlayRaw(h, pin.AddrOfPinnedObject(), Px, Px, 4); }
            finally { pin.Free(); }
        }
        else
        {
            var t = new Texture_t { handle = (v == "rgba" ? rgba : bgra).NativePointer, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
            OpenVR.Overlay.SetOverlayTexture(h, ref t);
        }
        Thread.Sleep(v.Contains("slow") ? 2000 : 120);
    }

    // mean linear luminance near center
    static float Read(D3DDevice dev, ID3D11Texture2D mirror, ID3D11Texture2D stage, Format f, int cx, int cy)
    {
        dev.Context.CopySubresourceRegion(stage, 0, 0, 0, 0, mirror, 0, new Vortice.Mathematics.Box(cx - Probe / 2, cy - Probe / 2, 0, cx + Probe / 2 + 1, cy + Probe / 2 + 1, 1));
        var map = dev.Context.Map(stage, 0, MapMode.Read);
        float s = 0;
        unsafe
        {
            for (int y = 0; y < Probe; y++)
            {
                var row = (byte*)map.DataPointer + (long)y * map.RowPitch;
                for (int x = 0; x < Probe; x++)
                {
                    if (f == Format.R16G16B16A16_Float)
                    {
                        var p = (Half*)(row + x * 8);
                        s += ((float)p[0] + (float)p[1] + (float)p[2]) / 3;
                    }
                    else
                    {
                        var p = row + x * 4;
                        var srgb = f is Format.R8G8B8A8_UNorm_SRgb or Format.B8G8R8A8_UNorm_SRgb;
                        float c = (p[0] + p[1] + p[2]) / 765f;
                        s += srgb ? MathF.Pow(c, 2.2f) : c;
                    }
                }
            }
        }
        dev.Context.Unmap(stage, 0);
        return s / (Probe * Probe);
    }
}
