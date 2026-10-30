using System.Text;

namespace DesktopVRMirror.Slime;

// read-only server check
static class SlimeProbe
{
    public static int Run(string outFile)
    {
        using var client = new SlimeClient();
        client.Start();
        var sb = new StringBuilder();
        var until = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < until)
        {
            var s = client.Status;
            if (s.Connected && s.OutputsKnown && s.Trackers.Count > 0) break;
            Thread.Sleep(200);
        }
        Thread.Sleep(1500);
        var st = client.Status;
        sb.AppendLine($"connected {st.Connected}, outputs known {st.OutputsKnown}, sending {st.Sending}, SteamVR roles {st.SteamVrShared}, VRChat OSC {st.VrcOsc}");
        foreach (var t in st.Trackers)
            sb.AppendLine($"device {t.DeviceId}: {t.Name} ({t.Detail}), battery {t.Battery:0.00}, {t.Voltage:0.00} V, charging {t.Charging}, online {t.Online}, runtime {t.Runtime}");
        sb.AppendLine($"lowest: {st.Lowest?.Name} {st.Lowest?.Battery:0.00}");
        File.WriteAllText(outFile, sb.ToString());
        return st.Connected ? 0 : 1;
    }
}
