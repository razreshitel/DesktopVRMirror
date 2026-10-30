using System.Net.WebSockets;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Slime;

// SlimeVR server over SolarXR websocket
sealed class SlimeClient : IDisposable
{
    const string Url = "ws://127.0.0.1:21110";
    const int RetryMs = 3000;

    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    readonly object _lock = new();
    ClientWebSocket? _ws;
    bool _connected;
    List<SlimeTracker> _trackers = new();
    SlimeSteamVr? _steam;
    SlimeOsc? _osc;
    bool _settingsKnown;
    bool _paused;
    int _loggedFields;
    SlimeOutputs? _saved;
    uint _tx = 1;
    readonly HashSet<uint> _ours = new();
    // reset countdown
    SlimeResetKind _resetKind;
    long _resetEnd, _resetStart;

    // outputs before tracking off, persisted
    public SlimeOutputs? Saved
    {
        get { lock (_lock) return _saved; }
        set { lock (_lock) _saved = value; }
    }

    public event Action<SlimeOutputs?>? SavedChanged;
    // our reset: kind, seconds left, finished
    public event Action<SlimeResetKind, float, bool>? ResetUpdate;

    public void Start() => Task.Run(Run);

    public SlimeStatus Status
    {
        get
        {
            lock (_lock)
            {
                if (!_connected) return SlimeStatus.Off;
                var steam = _steam?.Count ?? 0;
                var osc = _osc?.Enabled == true;
                SlimeResetState? reset = null;
                var now = Environment.TickCount64;
                if (_resetEnd > now)
                {
                    var total = MathF.Max(1, _resetEnd - _resetStart);
                    reset = new SlimeResetState(_resetKind, (_resetEnd - now) / 1000f, Math.Clamp((now - _resetStart) / total, 0f, 1f));
                }
                return new SlimeStatus(true, _trackers, steam > 0 || osc, _settingsKnown)
                {
                    Reset = reset,
                    SteamVrShared = steam,
                    VrcOsc = osc,
                    Restorable = _saved != null,
                    Paused = _paused,
                };
            }
        }
    }

    async Task Run()
    {
        var ct = _cts.Token;
        var lastError = "";
        while (!ct.IsCancellationRequested)
        {
            var ws = new ClientWebSocket();
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(2000);
                    await ws.ConnectAsync(new Uri(Url), timeout.Token);
                }
                lock (_lock)
                {
                    _ws = ws;
                    _connected = true;
                }
                lastError = "";
                Log.Info("SlimeVR server connected");
                await Send(SolarXr.StartFeed(1000));
                await Send(SolarXr.RequestSettings());
                await Send(SolarXr.RequestPause());
                await Receive(ws, ct);
                Log.Info("SlimeVR server disconnected");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var wasConnected = _connected;
                if (wasConnected) Log.Info($"SlimeVR server lost: {ex.Message}");
                else if (ex.Message != lastError && ex is not WebSocketException and not OperationCanceledException)
                    Log.Warn($"SlimeVR connect: {ex.Message}");
                lastError = ex.Message;
            }
            catch (OperationCanceledException) { }
            finally
            {
                lock (_lock)
                {
                    _ws = null;
                    _connected = false;
                    _trackers = new();
                    _steam = null;
                    _osc = null;
                    _settingsKnown = false;
                    _paused = false;
                    _resetEnd = 0;
                }
                ws.Dispose();
            }
            try { await Task.Delay(RetryMs, ct); }
            catch (OperationCanceledException) { }
        }
    }

    async Task Receive(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[1 << 16];
        using var msg = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return;
            msg.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            var data = msg.ToArray();
            msg.SetLength(0);
            if (r.MessageType != WebSocketMessageType.Binary) continue;
            try { Apply(SolarXr.Parse(data)); }
            catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException)
            {
                Log.Warn($"SlimeVR message skipped: {ex.Message}");
            }
        }
    }

    void Apply(SolarXr.Inbound m)
    {
        var events = new List<(SlimeResetKind, float, bool)>();
        lock (_lock)
        {
            if (m.Trackers != null) _trackers = m.Trackers;
            if (m.Paused is { } p && p != _paused)
            {
                _paused = p;
                Log.Info($"SlimeVR tracking {(p ? "paused" : "resumed")}");
            }
            if (m.SettingsFields > _loggedFields)
            {
                _loggedFields = m.SettingsFields;
                Log.Info($"SlimeVR settings fields: {m.SettingsFields}");
            }
            if (m.HasSettings)
            {
                var before = (_steam, _osc);
                if (m.SteamVr != null) _steam = m.SteamVr;
                if (m.Osc != null) _osc = m.Osc;
                // full response has OSC
                if (m.Osc != null) _settingsKnown = true;
                if (before != (_steam, _osc)) Log.Info($"SlimeVR outputs: SteamVR {_steam?.Count ?? -1} roles, auto {_steam?.Auto}, VRChat OSC {_osc?.Enabled}");
            }
            foreach (var (kind, finished, progress, duration, tx) in m.Resets)
            {
                var ours = tx is { } id && _ours.Contains(id);
                var now = Environment.TickCount64;
                if (finished)
                {
                    _resetEnd = 0;
                    if (ours) _ours.Remove(tx!.Value);
                }
                else
                {
                    _resetKind = kind;
                    _resetStart = now - progress;
                    _resetEnd = now + Math.Max(0, duration - progress);
                }
                if (ours && (finished || progress == 0)) events.Add((kind, finished ? 0 : Math.Max(0, duration - progress) / 1000f, finished));
            }
        }
        foreach (var (k, s, f) in events) ResetUpdate?.Invoke(k, s, f);
    }

    async Task Send(byte[] data)
    {
        ClientWebSocket? ws;
        lock (_lock) ws = _ws;
        if (ws is not { State: WebSocketState.Open }) return;
        await _sendLock.WaitAsync();
        try { await ws.SendAsync(data, WebSocketMessageType.Binary, true, _cts.Token); }
        catch (Exception ex) { Log.Warn($"SlimeVR send: {ex.Message}"); }
        finally { _sendLock.Release(); }
    }

    public void Reset(SlimeResetKind kind)
    {
        uint tx;
        lock (_lock)
        {
            if (!_connected) return;
            tx = _tx++;
            _ours.Add(tx);
        }
        // full reset: 5 s to stand
        float? delay = kind == SlimeResetKind.Full ? FullResetDelay : null;
        Log.Info($"SlimeVR reset {kind}");
        _ = Send(SolarXr.Reset(kind, tx, delay));
    }

    public const float FullResetDelay = 5f;

    public void SetPaused(bool paused)
    {
        lock (_lock)
            if (!_connected) return;
        Log.Info($"SlimeVR pause {paused}");
        _ = Send(SolarXr.SetPause(paused));
    }

    // off: SteamVR roles and VRChat OSC off, on: restore
    public void SetSending(bool on)
    {
        SlimeSteamVr? steam;
        SlimeOsc? osc;
        SlimeOutputs? saved;
        lock (_lock)
        {
            if (!_connected || !_settingsKnown) return;
            var sending = (_steam?.Count ?? 0) > 0 || _osc?.Enabled == true;
            if (on == sending) return;
            if (!on)
            {
                saved = _saved = new SlimeOutputs(_steam, _osc);
                steam = SlimeSteamVr.None;
                osc = _osc is { Enabled: true } o ? o with { Enabled = false } : null;
            }
            else
            {
                var s = _saved;
                var any = s != null && ((s.SteamVr?.Count ?? 0) > 0 || s.SteamVr?.Auto == true || s.Osc?.Enabled == true);
                // nothing saved: automatic roles
                steam = any ? s!.SteamVr : SlimeSteamVr.None with { Auto = true };
                osc = any && s!.Osc is { Enabled: true } so ? (_osc ?? so) with { Enabled = true } : null;
                saved = _saved = null;
            }
        }
        Log.Info($"SlimeVR tracking to VRChat {(on ? "on" : "off")}");
        SavedChanged?.Invoke(saved);
        _ = SendThenRefresh(SolarXr.ChangeOutputs(steam, osc));
    }

    async Task SendThenRefresh(byte[] change)
    {
        await Send(change);
        await Send(SolarXr.RequestSettings());
    }

    public void Dispose()
    {
        _cts.Cancel();
        lock (_lock) _ws?.Abort();
    }
}
