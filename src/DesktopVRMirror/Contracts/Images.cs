namespace DesktopVRMirror.Contracts;

// RGBA8, straight alpha; Key unique per content
public sealed record ImageData(long Key, int Width, int Height, byte[] Rgba)
{
    static long _next;
    public static long NextKey() => Interlocked.Increment(ref _next);
}
