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
    string? _artFor;
    GlobalSystemMediaTransportControlsSession? _session;
    ImageData? _art;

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
            // playing session wins over the system current one
            var s = _mgr!.GetSessions().FirstOrDefault(x => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? _mgr.GetCurrentSession();
            _session = s;
            if (s == null)
            {
                Current = MediaInfo.None;
                return;
            }
            var props = await s.TryGetMediaPropertiesAsync();
            var playback = s.GetPlaybackInfo();
            // art once per track
            var track = $"{s.SourceAppUserModelId}|{props.Title}|{props.Artist}|{props.AlbumTitle}";
            if (track != _artFor)
            {
                _artFor = track;
                _art = null;
                if (props.Thumbnail != null)
                {
                    using var ras = await props.Thumbnail.OpenReadAsync();
                    using var st = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ras);
                    var ms = new MemoryStream();
                    await st.CopyToAsync(ms);
                    _art = ImageDecode.Decode(ms.ToArray(), 256);
                }
                // thumbnail may come later
                else _artFor = null;
            }
            var next = new MediaInfo(true, props.Title ?? "", props.Artist ?? "", s.SourceAppUserModelId ?? "",
                playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) { Art = _art };
            if (next.Source != Current.Source || next.Playing != Current.Playing)
                Log.Info($"Media: {next.Source} {playback.PlaybackStatus} \"{next.Title}\", sessions {_mgr.GetSessions().Count}");
            Current = next;
        }
        catch (Exception ex)
        {
            Log.Warn($"Media refresh: {ex.Message}");
        }
    }

    GlobalSystemMediaTransportControlsSession? Target => _session ?? _mgr?.GetCurrentSession();

    // refresh soon after a command
    void Soon() => _nextAt = Environment.TickCount64 + 250;

    public void PlayPause() { _ = Target?.TryTogglePlayPauseAsync(); Soon(); }
    public void Next() { _ = Target?.TrySkipNextAsync(); Soon(); }
    public void Previous() { _ = Target?.TrySkipPreviousAsync(); Soon(); }
}
