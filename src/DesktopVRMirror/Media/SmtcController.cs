using DesktopVRMirror.Contracts;
using Windows.Media.Control;

namespace DesktopVRMirror.Media;

// Windows media session: track info and transport
sealed class SmtcController
{
    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    long _nextAt;
    bool _starting;

    public MediaInfo Current { get; private set; } = MediaInfo.None;

    public void Tick()
    {
        var now = Environment.TickCount64;
        if (now < _nextAt) return;
        _nextAt = now + 1000;
        if (_mgr == null)
        {
            if (!_starting) _ = Start();
            return;
        }
        _ = Refresh();
    }

    async Task Start()
    {
        _starting = true;
        try { _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception ex) { Log.Warn($"Media session: {ex.Message}"); }
    }

    async Task Refresh()
    {
        try
        {
            var s = _mgr!.GetCurrentSession();
            if (s == null)
            {
                Current = MediaInfo.None;
                return;
            }
            var props = await s.TryGetMediaPropertiesAsync();
            var playback = s.GetPlaybackInfo();
            Current = new MediaInfo(true, props.Title ?? "", props.Artist ?? "", s.SourceAppUserModelId ?? "",
                playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        }
        catch (Exception ex)
        {
            Log.Warn($"Media refresh: {ex.Message}");
        }
    }

    public void PlayPause() => _ = _mgr?.GetCurrentSession()?.TryTogglePlayPauseAsync();
    public void Next() => _ = _mgr?.GetCurrentSession()?.TrySkipNextAsync();
    public void Previous() => _ = _mgr?.GetCurrentSession()?.TrySkipPreviousAsync();
}
