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
    readonly HashSet<GlobalSystemMediaTransportControlsSession> _hooked = new();
    volatile bool _refreshing;
    bool? _expect;
    long _expectUntil;

    // Windows events trigger an early refresh
    void Wake() => Interlocked.Exchange(ref _nextAt, 0);

    void Hook()
    {
        foreach (var s in _mgr!.GetSessions())
        {
            if (!_hooked.Add(s)) continue;
            s.PlaybackInfoChanged += (_, _) => Wake();
            s.MediaPropertiesChanged += (_, _) => Wake();
        }
    }

    public void Tick()
    {
        var now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _nextAt) || _refreshing) return;
        Interlocked.Exchange(ref _nextAt, now + 1000);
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
        try
        {
            var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            mgr.SessionsChanged += (_, _) => Wake();
            mgr.CurrentSessionChanged += (_, _) => Wake();
            _mgr = mgr;
        }
        catch (Exception ex) { Log.Warn($"Media session: {ex.Message}"); }
    }

    async Task Refresh()
    {
        _refreshing = true;
        try
        {
            Hook();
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
            // players lag behind a toggle
            if (_expect is { } want)
            {
                if (next.Playing == want || Environment.TickCount64 > _expectUntil) _expect = null;
                else next = next with { Playing = want };
            }
            if (next.Source != Current.Source || next.Playing != Current.Playing)
                Log.Info($"Media: {next.Source} {playback.PlaybackStatus} \"{next.Title}\", sessions {_mgr.GetSessions().Count}");
            Current = next;
        }
        catch (Exception ex)
        {
            Log.Warn($"Media refresh: {ex.Message}");
        }
        finally { _refreshing = false; }
    }

    GlobalSystemMediaTransportControlsSession? Target => _session ?? _mgr?.GetCurrentSession();

    // refresh soon after a command
    void Soon() => Interlocked.Exchange(ref _nextAt, Environment.TickCount64 + 250);

    public void PlayPause()
    {
        if (Target is not { } t) return;
        _ = t.TryTogglePlayPauseAsync();
        // show it at once, refresh confirms
        if (Current.HasSession)
        {
            _expect = !Current.Playing;
            _expectUntil = Environment.TickCount64 + 2000;
            Current = Current with { Playing = _expect.Value };
        }
        Soon();
    }
    // pause every playing session
    public void StopAll()
    {
        if (_mgr == null) return;
        foreach (var s in _mgr.GetSessions())
            if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                _ = s.TryPauseAsync();
        if (Current.HasSession)
        {
            _expect = false;
            _expectUntil = Environment.TickCount64 + 2000;
            Current = Current with { Playing = false };
        }
        Soon();
    }

    public void Next() { _ = Target?.TrySkipNextAsync(); Soon(); }
    public void Previous() { _ = Target?.TrySkipPreviousAsync(); Soon(); }
}
