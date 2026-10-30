namespace DesktopVRMirror.Contracts;

public enum SlimeResetKind { Yaw, Full, Mounting }

// Battery 0..1, NaN = unknown
public sealed record SlimeTracker(
    int DeviceId,
    string Name,
    string? Detail,
    float Battery,
    float Voltage,
    bool Charging,
    bool Online)
{
    // remaining runtime, null = unknown
    public TimeSpan? Runtime { get; init; }
}

// running reset countdown
public sealed record SlimeResetState(SlimeResetKind Kind, float Remaining, float Progress);

public sealed record SlimeStatus(
    bool Connected,
    IReadOnlyList<SlimeTracker> Trackers,
    // trackers reach SteamVR or VRChat OSC
    bool Sending,
    // settings known, toggle possible
    bool OutputsKnown)
{
    public SlimeResetState? Reset { get; init; }

    // shared SteamVR roles now
    public int SteamVrShared { get; init; }
    public bool VrcOsc { get; init; }

    // outputs saved by tracking off
    public bool Restorable { get; init; }

    // body frozen, follows head
    public bool Paused { get; init; }

    // lowest online battery
    public SlimeTracker? Lowest => Trackers.Where(t => t.Online && !float.IsNaN(t.Battery)).MinBy(t => t.Battery);

    public static readonly SlimeStatus Off = new(false, Array.Empty<SlimeTracker>(), false, false);
}
