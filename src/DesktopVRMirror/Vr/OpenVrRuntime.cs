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
        if (!CanConnect(out var why))
        {
            LastError = why;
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

    // non-admin connect kills SteamVR's namespace pipe
    internal static bool CanConnect(out string why)
    {
        why = "SteamVR runs as administrator, start DesktopVRMirror as administrator";
        return !ServerElevated() || SelfElevated();
    }

    static bool SelfElevated()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    // denied token = elevated
    internal static bool ServerElevated()
    {
        var server = Process.GetProcessesByName("vrserver");
        try
        {
            foreach (var p in server)
            {
                var h = OpenProcess(0x1000, false, p.Id);
                if (h == IntPtr.Zero) return true;
                try
                {
                    if (!OpenProcessToken(h, 8, out var t)) return true;
                    try { return GetTokenInformation(t, 20, out var e, 4, out _) && e != 0; }
                    finally { CloseHandle(t); }
                }
                finally { CloseHandle(h); }
            }
            return false;
        }
        finally
        {
            foreach (var p in server) p.Dispose();
        }
    }

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int cls, out int value, int len, out int ret);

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
