using DesktopVRMirror.Contracts;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DesktopVRMirror.Voice;

// mic capture, auto stop, transcribe
sealed class Dictation : IDisposable
{
    const int FrameMs = 20;
    const int SpeechFrames = 5, SilenceFrames = 65, NoSpeechFrames = 400, MaxFrames = 1450, LeadFrames = 15;
    const float MinThreshold = 0.006f;

    readonly SpeechModel _model = new();
    readonly object _lock = new();
    WasapiCapture? _cap;
    CancellationTokenSource? _cts;
    readonly List<float> _buf = new();
    int _rate, _frameLen, _frames, _speechRun, _silence, _speechStart = -1;
    float _floor = -1, _acc;
    int _accN;
    long _messageUntil;

    public VoiceState State { get; private set; }
    // mic level or download progress
    public float Level { get; private set; }
    public string? Message => Environment.TickCount64 < _messageUntil ? _message : null;
    string? _message;

    // whisper code, null: detect
    public string? Language { get; set; }

    // final text, worker thread
    public event Action<string>? Recognized;

    public void Toggle()
    {
        lock (_lock)
        {
            switch (State)
            {
                case VoiceState.Idle: Start(); break;
                case VoiceState.Listening: Finish(); break;
                case VoiceState.Downloading:
                    _cts?.Cancel();
                    break;
            }
        }
    }

    void Say(string msg, int ms = 4000)
    {
        _message = msg;
        _messageUntil = Environment.TickCount64 + ms;
    }

    void Start()
    {
        _message = null;
        if (!SpeechModel.Downloaded)
        {
            State = VoiceState.Downloading;
            Level = 0;
            var cts = _cts = new CancellationTokenSource();
            Task.Run(async () =>
            {
                try
                {
                    await SpeechModel.Download(p => Level = p, cts.Token);
                    lock (_lock)
                    {
                        State = VoiceState.Idle;
                        Start();
                    }
                }
                catch (Exception ex)
                {
                    lock (_lock)
                    {
                        State = VoiceState.Idle;
                        Say(cts.IsCancellationRequested ? "Загрузка отменена" : "Не удалось скачать модель речи");
                    }
                    if (!cts.IsCancellationRequested) Log.Warn($"Speech model download: {ex.Message}");
                }
            });
            return;
        }
        // load while the user speaks
        Task.Run(() =>
        {
            try { _model.Load(); }
            catch (Exception ex) { Log.Error("Speech model load", ex); }
        });
        try
        {
            using var en = new MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            _cap = new WasapiCapture(dev, true, 30);
            var f = _cap.WaveFormat;
            _rate = f.SampleRate;
            _frameLen = _rate * FrameMs / 1000;
            _buf.Clear();
            _frames = _speechRun = _silence = _accN = 0;
            _speechStart = -1;
            _floor = -1;
            _acc = 0;
            Level = 0;
            _cap.DataAvailable += OnData;
            _cap.StartRecording();
            State = VoiceState.Listening;
            Log.Info($"Dictation: {dev.FriendlyName}, {f.SampleRate} Hz {f.Channels} ch {f.BitsPerSample} bit {f.Encoding}");
        }
        catch (Exception ex)
        {
            Log.Error("Dictation start", ex);
            StopCapture();
            State = VoiceState.Idle;
            Say("Микрофон недоступен");
        }
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        lock (_lock)
        {
            if (State != VoiceState.Listening || sender != _cap) return;
            var f = _cap!.WaveFormat;
            var bytesPer = f.BitsPerSample / 8;
            var block = bytesPer * f.Channels;
            // shared mode 32 bit is float
            var isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat || (f.Encoding == WaveFormatEncoding.Extensible && bytesPer == 4);
            for (int i = 0; i + block <= e.BytesRecorded; i += block)
            {
                float sum = 0;
                for (int c = 0; c < f.Channels; c++) sum += Sample(e.Buffer, i + c * bytesPer, bytesPer, isFloat);
                var v = sum / f.Channels;
                _buf.Add(v);
                _acc += v * v;
                if (++_accN < _frameLen) continue;
                var rms = MathF.Sqrt(_acc / _accN);
                _acc = 0;
                _accN = 0;
                if (Frame(rms))
                {
                    Finish();
                    return;
                }
            }
        }
    }

    static float Sample(byte[] b, int i, int bytes, bool isFloat) => bytes switch
    {
        4 when isFloat => BitConverter.ToSingle(b, i),
        4 => BitConverter.ToInt32(b, i) / 2147483648f,
        3 => ((b[i] << 8 | b[i + 1] << 16 | b[i + 2] << 24) >> 8) / 8388608f,
        2 => BitConverter.ToInt16(b, i) / 32768f,
        _ => 0,
    };

    // true: stop now
    bool Frame(float rms)
    {
        _frames++;
        Level = Math.Clamp(rms * 12f, 0f, 1f);
        if (_floor < 0) _floor = rms;
        var thr = MathF.Max(_floor * 3.5f, MinThreshold);
        var started = _speechStart >= 0;
        var loud = rms > (started ? MathF.Max(_floor * 2f, MinThreshold * 0.7f) : thr);
        if (!loud)
        {
            // floor follows quiet frames
            _floor = rms < _floor ? rms : _floor + (rms - _floor) * 0.02f;
            _speechRun = 0;
            _silence++;
        }
        else
        {
            _silence = 0;
            if (!started && ++_speechRun >= SpeechFrames) _speechStart = Math.Max(0, _frames - SpeechFrames - LeadFrames);
        }
        if (_speechStart >= 0) return _silence >= SilenceFrames || _frames >= MaxFrames;
        return _frames >= NoSpeechFrames;
    }

    void Finish()
    {
        var start = _speechStart;
        var frames = _frames - Math.Max(0, _silence - LeadFrames);
        StopCapture();
        if (start < 0)
        {
            State = VoiceState.Idle;
            Say("Речь не услышана");
            return;
        }
        var from = Math.Min(start * _frameLen, _buf.Count);
        var to = Math.Clamp(frames * _frameLen, from, _buf.Count);
        var pcm = Resample(_buf.GetRange(from, to - from).ToArray(), _rate);
        _buf.Clear();
        State = VoiceState.Transcribing;
        var lang = Language;
        Task.Run(() =>
        {
            string text = "";
            try { text = _model.Transcribe(pcm, lang); }
            catch (Exception ex) { Log.Error("Transcribe", ex); }
            lock (_lock)
            {
                State = VoiceState.Idle;
                if (text.Length == 0) Say("Ничего не распознано");
            }
            if (text.Length > 0) Recognized?.Invoke(text);
        });
    }

    void StopCapture()
    {
        var cap = _cap;
        _cap = null;
        Level = 0;
        if (cap == null) return;
        cap.DataAvailable -= OnData;
        // stop off the audio thread
        Task.Run(() =>
        {
            try
            {
                cap.StopRecording();
                Thread.Sleep(100);
                cap.Dispose();
            }
            catch (Exception ex) { Log.Warn($"Dictation stop: {ex.Message}"); }
        });
    }

    // box filter then linear, to 16 kHz
    public static float[] Resample(float[] src, int rate)
    {
        const int Target = 16000;
        var minLen = Target;
        if (rate == Target) return Pad(src, minLen);
        var ratio = rate / (double)Target;
        var n = (int)(src.Length / ratio);
        var dst = new float[n];
        var half = Math.Max(0, (int)(ratio / 2));
        for (int i = 0; i < n; i++)
        {
            var c = (int)(i * ratio);
            float sum = 0;
            int cnt = 0;
            for (int k = Math.Max(0, c - half); k <= Math.Min(src.Length - 1, c + half); k++)
            {
                sum += src[k];
                cnt++;
            }
            dst[i] = cnt > 0 ? sum / cnt : 0;
        }
        return Pad(dst, minLen);
    }

    // whisper wants 1 s+
    static float[] Pad(float[] a, int min)
    {
        if (a.Length >= min + 3200) return a;
        var r = new float[Math.Max(min, a.Length) + 3200];
        Array.Copy(a, 0, r, 1600, a.Length);
        return r;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            StopCapture();
        }
        _model.Dispose();
    }
}
