using NAudio.Wave;

namespace DesktopVRMirror.Voice;

// offline wav check
static class VoiceTest
{
    public static int Run(string wav, string outFile, string? lang = null)
    {
        using var file = new WaveFileReader(wav);
        var r = file.ToSampleProvider();
        var all = new List<float>();
        var buf = new float[r.WaveFormat.SampleRate * r.WaveFormat.Channels];
        int n;
        while ((n = r.Read(buf, 0, buf.Length)) > 0)
            for (int i = 0; i + r.WaveFormat.Channels <= n; i += r.WaveFormat.Channels)
            {
                float s = 0;
                for (int c = 0; c < r.WaveFormat.Channels; c++) s += buf[i + c];
                all.Add(s / r.WaveFormat.Channels);
            }
        using var model = new SpeechModel();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        model.Load();
        var load = sw.ElapsedMilliseconds;
        var lines = new List<string> { $"load {load} ms" };
        // second run is warm
        for (int k = 0; k < 2; k++)
        {
            sw.Restart();
            var text = model.Transcribe(Dictation.Resample(all.ToArray(), r.WaveFormat.SampleRate), lang);
            lines.Add($"run {k}: {sw.ElapsedMilliseconds} ms: {text}");
        }
        File.WriteAllLines(outFile, lines);
        return 0;
    }
}
