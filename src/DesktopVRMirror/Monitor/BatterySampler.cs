using DesktopVRMirror.Contracts;
using Valve.VR;

namespace DesktopVRMirror.Monitor;

// OpenVR battery properties, every 10 s
sealed class BatterySampler
{
    long _nextAt;

    public IReadOnlyList<BatteryInfo> Current { get; private set; } = Array.Empty<BatteryInfo>();

    public void Tick()
    {
        var now = Environment.TickCount64;
        if (now < _nextAt) return;
        _nextAt = now + 10000;

        var list = new List<BatteryInfo>();
        var sys = OpenVR.System;
        for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
        {
            if (!sys.IsTrackedDeviceConnected(i)) continue;
            var err = ETrackedPropertyError.TrackedProp_Success;
            if (!sys.GetBoolTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceProvidesBatteryStatus_Bool, ref err) || err != ETrackedPropertyError.TrackedProp_Success)
                continue;
            var pct = sys.GetFloatTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceBatteryPercentage_Float, ref err);
            if (err != ETrackedPropertyError.TrackedProp_Success) continue;
            var charging = sys.GetBoolTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceIsCharging_Bool, ref err);

            var cls = sys.GetTrackedDeviceClass(i);
            var role = sys.GetControllerRoleForTrackedDeviceIndex(i);
            var (dev, name) = cls switch
            {
                ETrackedDeviceClass.HMD => (BatteryDevice.Hmd, "Шлем"),
                ETrackedDeviceClass.Controller when role == ETrackedControllerRole.LeftHand => (BatteryDevice.LeftController, "Левый"),
                ETrackedDeviceClass.Controller when role == ETrackedControllerRole.RightHand => (BatteryDevice.RightController, "Правый"),
                _ => (BatteryDevice.Tracker, $"Трекер {i}"),
            };
            list.Add(new BatteryInfo(dev, name, pct, charging, BatterySource.OpenVr, DateTime.Now));
        }
        Current = list;
    }
}
