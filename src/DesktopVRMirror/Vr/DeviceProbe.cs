using System.Text;
using Valve.VR;

namespace DesktopVRMirror.Vr;

static class DeviceProbe
{
    // read-only device dump
    public static string Run()
    {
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
            return sb.ToString();
        }
        finally { OpenVR.Shutdown(); }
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
