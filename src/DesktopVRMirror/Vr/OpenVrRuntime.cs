using System.Diagnostics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace DesktopVRMirror.Vr;

sealed class OpenVrRuntime : IDisposable
{
    static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();

    public bool Running { get; private set; }
    public string? LastError { get; private set; }

    public event Action? QuitRequested;
    public event Action<VREvent_t>? Event;

    public bool TryInit()
    {
        // never launch SteamVR ourselves
        if (!Ready())
        {
            LastError = "SteamVR not running";
            return false;
        }
        var err = EVRInitError.None;
        OpenVR.Init(ref err, EVRApplicationType.VRApplication_Background);
        if (err != EVRInitError.None)
        {
            LastError = err.ToString();
            return false;
        }
        OpenVR.Shutdown();
        OpenVR.Init(ref err, EVRApplicationType.VRApplication_Overlay);
        if (err != EVRInitError.None)
        {
            LastError = err.ToString();
            return false;
        }
        Running = true;
        LastError = null;
        Log.Info($"OpenVR ready, runtime {OpenVR.System.GetRuntimeVersion()}");
        return true;
    }

    // server and monitor settled
    static bool Ready()
    {
        var server = Process.GetProcessesByName("vrserver");
        var monitor = Process.GetProcessesByName("vrmonitor");
        try
        {
            if (server.Length == 0 || monitor.Length == 0) return false;
            foreach (var m in monitor)
                try { if (!m.Responding) return false; }
                catch { }
            foreach (var p in server)
                try { if (DateTime.Now - p.StartTime < TimeSpan.FromSeconds(5)) return false; }
                catch { }
            return true;
        }
        finally
        {
            foreach (var p in server) p.Dispose();
            foreach (var p in monitor) p.Dispose();
        }
    }

    public int AdapterIndex
    {
        get
        {
            int idx = -1;
            OpenVR.System.GetDXGIOutputInfo(ref idx);
            return idx;
        }
    }

    public bool HmdPresent => OpenVR.System.IsTrackedDeviceConnected(OpenVR.k_unTrackedDeviceIndex_Hmd);

    public float DisplayHz
    {
        get
        {
            var err = ETrackedPropertyError.TrackedProp_Success;
            return OpenVR.System.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref err);
        }
    }

    public void PollEvents()
    {
        var ev = new VREvent_t();
        while (OpenVR.System.PollNextEvent(ref ev, EventSize))
        {
            if ((EVREventType)ev.eventType == EVREventType.VREvent_Quit)
            {
                Log.Info("SteamVR quit");
                OpenVR.System.AcknowledgeQuit_Exiting();
                QuitRequested?.Invoke();
                return;
            }
            Event?.Invoke(ev);
        }
    }

    // pace to compositor
    public void WaitFrame(uint timeoutMs) => OpenVR.Overlay.WaitFrameSync(timeoutMs);

    public void Dispose()
    {
        if (!Running) return;
        Running = false;
        OpenVR.Shutdown();
    }
}
