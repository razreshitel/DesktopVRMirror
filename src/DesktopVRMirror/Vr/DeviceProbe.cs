using System.Text;
using Valve.VR;

namespace DesktopVRMirror.Vr;

static class DeviceProbe
{
    // read-only device dump
    public static string Run()
    {
        if (!OpenVrRuntime.CanConnect(out var why)) return why;
        var err = EVRInitError.None;
        OpenVR.Init(ref err, EVRApplicationType.VRApplication_Background);
        if (err != EVRInitError.None) return $"OpenVR init: {err}";
        try
        {
            var sb = new StringBuilder();
            var sys = OpenVR.System;
            int adapter = -1;
            sys.GetDXGIOutputInfo(ref adapter);
            sb.AppendLine($"runtime {sys.GetRuntimeVersion()}, dxgi adapter {adapter}");
            for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
            {
                if (!sys.IsTrackedDeviceConnected(i)) continue;
                var cls = sys.GetTrackedDeviceClass(i);
                var role = sys.GetControllerRoleForTrackedDeviceIndex(i);
                sb.AppendLine($"[{i}] {cls} role={role}");
                foreach (var p in new[]
                {
                    ETrackedDeviceProperty.Prop_TrackingSystemName_String,
                    ETrackedDeviceProperty.Prop_ModelNumber_String,
                    ETrackedDeviceProperty.Prop_ControllerType_String,
                    ETrackedDeviceProperty.Prop_RenderModelName_String,
                    ETrackedDeviceProperty.Prop_InputProfilePath_String,
                })
                    sb.AppendLine($"    {p} = {Str(i, p)}");
                sb.AppendLine($"    battery provided={Bool(i, ETrackedDeviceProperty.Prop_DeviceProvidesBatteryStatus_Bool)} " +
                              $"pct={Float(i, ETrackedDeviceProperty.Prop_DeviceBatteryPercentage_Float)} " +
                              $"charging={Bool(i, ETrackedDeviceProperty.Prop_DeviceIsCharging_Bool)}");
                if (cls == ETrackedDeviceClass.HMD)
                    sb.AppendLine($"    hz={Float(i, ETrackedDeviceProperty.Prop_DisplayFrequency_Float)}");
            }
            Overlays(sb);
            return sb.ToString();
        }
        finally { OpenVR.Shutdown(); }
    }

    // alpha stats of one frame per monitor
    public static string CaptureAlpha()
    {
        var sb = new StringBuilder();
        using (var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>())
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
                using (adapter)
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                        using (output)
                        using (var o6 = output.QueryInterfaceOrNull<Vortice.DXGI.IDXGIOutput6>())
                        {
                            var d1 = o6?.Description1;
                            sb.AppendLine($"adapter {a} {adapter.Description1.Description} output {output.Description.DeviceName} colorspace={d1?.ColorSpace} bits={d1?.BitsPerColor}");
                        }
        using var dev = new Gfx.D3DDevice(0);
        // desktop duplication per output
        using (var dxgiDev = dev.Device.QueryInterface<Vortice.DXGI.IDXGIDevice>())
        using (var ad = dxgiDev.GetAdapter())
            for (uint o = 0; ad.EnumOutputs(o, out var output).Success; o++)
                using (output)
                using (var o1 = output.QueryInterface<Vortice.DXGI.IDXGIOutput1>())
                {
                    try
                    {
                        using var dup = o1.DuplicateOutput(dev.Device);
                        Vortice.DXGI.IDXGIResource? res = null;
                        for (int i = 0; i < 10; i++)
                        {
                            if (dup.AcquireNextFrame(200, out var info, out res).Success && info.LastPresentTime != 0) break;
                            res?.Dispose(); res = null;
                            try { dup.ReleaseFrame(); } catch { }
                        }
                        if (res == null) { sb.AppendLine($"DDA {output.Description.DeviceName}: no frame"); continue; }
                        using (res)
                        using (var tex = res.QueryInterface<Vortice.Direct3D11.ID3D11Texture2D>())
                            sb.AppendLine($"DDA {output.Description.DeviceName}: {Stats(dev, tex)}");
                        dup.ReleaseFrame();
                    }
                    catch (Exception ex) { sb.AppendLine($"DDA {output.Description.DeviceName}: {ex.Message}"); }
                }
        var rt = Capture.WgcInterop.CreateDevice(dev.Device);
        foreach (var mon in Capture.MonitorSource.Enumerate())
        {
            using var cap = new Capture.WgcCapture(rt, Capture.WgcInterop.ForMonitor(mon.Handle), true);
            Capture.CapturedFrame? frame = null;
            int got = 0;
            // let a few frames pass
            for (int i = 0; i < 150 && got < 20; i++)
            {
                Thread.Sleep(20);
                var f = cap.TryGetFrame();
                if (f == null) continue;
                got++;
                frame?.Dispose();
                frame = f;
            }
            sb.AppendLine($"{mon.Info.Id}: frames {got}");
            if (frame == null) { sb.AppendLine($"{mon.Info.Id}: no frame"); continue; }
            using (frame)
            {
                sb.AppendLine($"{mon.Info.Id}: {frame.Width}x{frame.Height} {Stats(dev, frame.Texture)}");
                // overlay path: copy, mips
                using var ot = new Gfx.OverlayTexture(dev);
                ot.Ensure(frame.Width, frame.Height, true);
                dev.Context.CopySubresourceRegion(ot.Texture!, 0, 0, 0, 0, frame.Texture, 0, new Vortice.Mathematics.Box(0, 0, 0, frame.Width, frame.Height, 1));
                ot.GenerateMips();
                var levels = ot.Texture!.Description.MipLevels;
                for (uint m = 0; m < levels; m += 2)
                    sb.AppendLine($"  mip {m}: {Stats(dev, ot.Texture!, m)}");
            }
        }
        return sb.ToString();
    }

    // alpha and brightness of a texture
    static string Stats(Gfx.D3DDevice dev, Vortice.Direct3D11.ID3D11Texture2D tex, uint mip = 0)
    {
        var d = tex.Description;
        d.Usage = Vortice.Direct3D11.ResourceUsage.Staging;
        d.BindFlags = Vortice.Direct3D11.BindFlags.None;
        d.CPUAccessFlags = Vortice.Direct3D11.CpuAccessFlags.Read;
        d.MiscFlags = Vortice.Direct3D11.ResourceOptionFlags.None;
        using var st = dev.Device.CreateTexture2D(d);
        dev.Context.CopyResource(st, tex);
        var map = dev.Context.Map(st, mip, Vortice.Direct3D11.MapMode.Read);
        d.Width = Math.Max(1, d.Width >> (int)mip);
        d.Height = Math.Max(1, d.Height >> (int)mip);
        long zero = 0, full = 0, other = 0, sum = 0;
        unsafe
        {
            for (int y = 0; y < d.Height; y += 4)
            {
                var row = (byte*)map.DataPointer + (long)y * map.RowPitch;
                for (int x = 0; x < d.Width; x += 4)
                {
                    var p = row + x * 4;
                    var a = p[3];
                    if (a == 0) zero++; else if (a == 255) full++; else other++;
                    sum += p[0] + p[1] + p[2];
                }
            }
        }
        dev.Context.Unmap(st, mip);
        var n = Math.Max(1, zero + full + other);
        return $"{d.Format} alpha0={zero * 100 / n}% alpha255={full * 100 / n}% other={other * 100 / n}% meanRgb={sum / n / 3}";
    }

    // our overlays as SteamVR sees them
    static void Overlays(StringBuilder sb)
    {
        var ov = OpenVR.Overlay;
        if (ov == null) { sb.AppendLine("overlay interface unavailable"); return; }
        var keys = new List<string> { "dvrm.watch", "dvrm.keyboard", "dvrm.toast", "dvrm.laser.Left", "dvrm.laser.Right", "dvrm.cursor.Left", "dvrm.cursor.Right" };
        // window ids from the app log
        var log = Path.Combine(Config.Paths.LogDir, "desktopvrmirror.log");
        if (File.Exists(log))
        {
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(new StreamReader(fs).ReadToEnd(), @"Overlay created (\S+)"))
                keys.Add("dvrm." + m.Groups[1].Value);
        }
        foreach (var key in keys.Distinct())
        {
            ulong h = 0;
            var e = ov.FindOverlay(key, ref h);
            if (e != EVROverlayError.None) { sb.AppendLine($"{key}: {e}"); continue; }
            float a = 0, r = 0, g = 0, b = 0, w = 0;
            ov.GetOverlayAlpha(h, ref a);
            ov.GetOverlayColor(h, ref r, ref g, ref b);
            ov.GetOverlayWidthInMeters(h, ref w);
            uint sort = 0;
            ov.GetOverlaySortOrder(h, ref sort);
            var tt = VROverlayTransformType.VROverlayTransform_Absolute;
            ov.GetOverlayTransformType(h, ref tt);
            uint tw = 0, th = 0, flags = 0;
            var te = ov.GetOverlayTextureSize(h, ref tw, ref th);
            ov.GetOverlayFlags(h, ref flags);
            var bounds = new VRTextureBounds_t();
            ov.GetOverlayTextureBounds(h, ref bounds);
            sb.AppendLine($"{key}: visible={ov.IsOverlayVisible(h)} alpha={a:0.00} color={r:0.00},{g:0.00},{b:0.00} width={w:0.00} sort={sort} transform={tt} tex={tw}x{th} ({te}) flags=0x{flags:X} bounds={bounds.uMin:0.00},{bounds.vMin:0.00},{bounds.uMax:0.00},{bounds.vMax:0.00}");
        }
    }

    static string Str(uint i, ETrackedDeviceProperty p)
    {
        var err = ETrackedPropertyError.TrackedProp_Success;
        var sb = new StringBuilder(512);
        OpenVR.System.GetStringTrackedDeviceProperty(i, p, sb, 512, ref err);
        return err == ETrackedPropertyError.TrackedProp_Success ? sb.ToString() : err.ToString();
    }

    static string Bool(uint i, ETrackedDeviceProperty p)
    {
        var err = ETrackedPropertyError.TrackedProp_Success;
        var v = OpenVR.System.GetBoolTrackedDeviceProperty(i, p, ref err);
        return err == ETrackedPropertyError.TrackedProp_Success ? v.ToString() : err.ToString();
    }

    static string Float(uint i, ETrackedDeviceProperty p)
    {
        var err = ETrackedPropertyError.TrackedProp_Success;
        var v = OpenVR.System.GetFloatTrackedDeviceProperty(i, p, ref err);
        return err == ETrackedPropertyError.TrackedProp_Success ? v.ToString("0.###") : err.ToString();
    }
}
