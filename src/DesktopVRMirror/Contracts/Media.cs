namespace DesktopVRMirror.Contracts;

public sealed record MediaInfo(
    bool HasSession,
    string Title,
    string Artist,
    // app id, e.g. Spotify.exe
    string Source,
    bool Playing)
{
    public static readonly MediaInfo None = new(false, "", "", "", false);
}

// admin windows input helper
public sealed record ElevatedStatus(bool Running, string? LastResult);

public sealed record NotifyStatus(bool Listening, int Port, string? Error)
{
    public static readonly NotifyStatus Off = new(false, 42069, null);
}
