using System.Text.RegularExpressions;
using Whisper.net;

namespace DesktopVRMirror.Voice;

// whisper.cpp, local, ru + en
sealed class SpeechModel : IDisposable
{
    public const string FileName = "ggml-small-q5_1.bin";
    const string Url = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + FileName;
    // keeps English words in Latin
    const string Prompt = "Привет! Сегодня в VRChat, открой Discord и Steam, проверь settings. Okay, let's go.";
    static readonly string[] Languages = { "ru", "en" };
    static readonly Regex Junk = new(@"^(продолжение следует|субтитры|редактор субтитров|спасибо за просмотр|thanks for watching|thank you\.?$)", RegexOptions.IgnoreCase);

    public static string PathOnDisk => System.IO.Path.Combine(Config.Paths.ModelsDir, FileName);
    public static bool Downloaded => File.Exists(PathOnDisk);

    WhisperFactory? _factory;
    WhisperProcessor? _proc;
    readonly object _lock = new();

    public static async Task Download(Action<float> progress, CancellationToken ct)
    {
        var part = PathOnDisk + ".part";
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var resp = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 190_085_487;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(part))
        {
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                progress(Math.Clamp(done / (float)total, 0f, 1f));
            }
        }
        File.Move(part, PathOnDisk, true);
    }

    public void Load()
    {
        lock (_lock)
        {
            if (_proc != null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _factory = WhisperFactory.FromPath(PathOnDisk);
            _proc = _factory.CreateBuilder()
                .WithLanguage("ru")
                .WithThreads(8)
                .WithPrompt(Prompt)
                .WithNoContext()
                .Build();
            Log.Info($"Speech model loaded in {sw.ElapsedMilliseconds} ms");
        }
    }

    // 16 kHz mono, null lang: detect
    public string Transcribe(float[] pcm, string? fixedLang = null)
    {
        lock (_lock)
        {
            Load();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var (lang, p) = fixedLang != null ? (fixedLang, 1f) : _proc!.DetectLanguageWithProbability(pcm, Languages);
            var detectMs = sw.ElapsedMilliseconds;
            _proc!.ChangeLanguage(lang ?? "ru");
            var parts = new List<string>();
            foreach (var seg in _proc.ProcessAsync(pcm).ToBlockingEnumerable())
            {
                var t = seg.Text.Trim();
                if (t.Length > 0 && !Junk.IsMatch(t)) parts.Add(t);
            }
            var text = Regex.Replace(string.Join(" ", parts), @"\s+", " ").Trim();
            Log.Info($"Speech {pcm.Length / 16000f:0.0} s, lang {lang} {p:0.00}, detect {detectMs} ms, total {sw.ElapsedMilliseconds} ms: {text.Length} chars");
            return text;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _proc?.Dispose();
            _factory?.Dispose();
            _proc = null;
            _factory = null;
        }
    }
}
