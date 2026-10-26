using System.Globalization;
using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Watch;

// draws widget tiles, shared by watch and editor
public sealed class WatchRenderer
{
    public sealed class Frame
    {
        public IBackend Backend = null!;
        public AppState State = null!;
        public UiTheme T = null!;
        public UiFonts Fonts = null!;
        public Vector2 Origin;
        public float Cell;
        public bool Interactive;
        public double Time;
        // editor: buttons even when not clickable
        public bool ShowAll;
    }

    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const float HoldSeconds = 1f;

    double _holdStart = -1;
    bool _holdFired;
    double _kbHoverStart = -1;

    public bool PickerOpen { get; set; }

    public static float Gap(float cell) => MathF.Max(2f, cell * 0.04f);

    public static (Vector2 Min, Vector2 Max) TileRect(Frame f, WatchWidget w)
    {
        var g = Gap(f.Cell);
        var min = f.Origin + new Vector2(w.X * f.Cell + g, w.Y * f.Cell + g);
        var max = f.Origin + new Vector2((w.X + w.W) * f.Cell - g, (w.Y + w.H) * f.Cell - g);
        return (min, max);
    }

    public static bool Shown(WatchSettings s, WatchWidget w) => s.Clickable || !WatchCatalog.IsButton(w.Type);

    public void Draw(Frame f, IReadOnlyList<WatchWidget> widgets)
    {
        for (var i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            if (!f.ShowAll && !Shown(f.State.Watch, w)) continue;
            ImGui.PushID(i);
            DrawWidget(f, w);
            ImGui.PopID();
        }
    }

    void DrawWidget(Frame f, WatchWidget w)
    {
        var (min, max) = TileRect(f, w);
        switch (w.Type)
        {
            case WatchCatalog.Time: DrawTime(f, w, min, max); break;
            case WatchCatalog.Date: DrawDate(f, w, min, max); break;
            case WatchCatalog.Fps: DrawFps(f, w, min, max); break;
            case WatchCatalog.FrameTime: DrawFrameTime(f, min, max); break;
            case WatchCatalog.Reproj: DrawReproj(f, w, min, max); break;
            case WatchCatalog.Cpu:
            case WatchCatalog.Gpu:
            case WatchCatalog.Ram:
            case WatchCatalog.Vram:
            case WatchCatalog.GpuTemp:
            case WatchCatalog.GpuPower:
                DrawMetric(f, w, min, max);
                break;
            case WatchCatalog.Batteries: DrawBatteries(f, w, min, max); break;
            case WatchCatalog.BatteryHmd: DrawBattery(f, min, max, BatteryDevice.Hmd, "Шлем"); break;
            case WatchCatalog.BatteryLeft: DrawBattery(f, min, max, BatteryDevice.LeftController, "Левый"); break;
            case WatchCatalog.BatteryRight: DrawBattery(f, min, max, BatteryDevice.RightController, "Правый"); break;
            case WatchCatalog.AddWindow: DrawAddWindow(f, min, max); break;
            case WatchCatalog.WatchLock: DrawWatchLock(f, min, max); break;
            case WatchCatalog.Media: DrawMedia(f, w, min, max); break;
            case WatchCatalog.Selected: DrawSelected(f, w, min, max); break;
            default:
                if (WatchCatalog.ActionOf(w.Type) is { } actionId) DrawActionButton(f, min, max, actionId);
                else Unknown(f, w, min, max);
                break;
        }
    }

    // text helpers

    static uint U32(Vector4 c) => ImGuiTheme.U32(c);

    static Vector2 Measure(ImFontPtr font, float size, string s)
    {
        ImGui.PushFont(font, size);
        var v = ImGui.CalcTextSize(s);
        ImGui.PopFont();
        return v;
    }

    static void Text(ImFontPtr font, float size, Vector2 pos, Vector4 col, string s)
    {
        ImGui.PushFont(font, size);
        ImGui.GetWindowDrawList().AddText(pos, U32(col), s);
        ImGui.PopFont();
    }

    static float Fit(ImFontPtr font, float size, float maxW, string s, float minSize)
    {
        while (size > minSize && Measure(font, size, s).X > maxW) size *= 0.92f;
        return size;
    }

    static void Centered(ImFontPtr font, float size, Vector2 center, Vector4 col, string s)
    {
        var m = Measure(font, size, s);
        Text(font, size, center - m / 2f, col, s);
    }

    static List<string> Wrap(ImFontPtr font, float size, string text, float maxW)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var test = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Measure(font, size, test).X > maxW)
            {
                lines.Add(line);
                line = word;
            }
            else line = test;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    static void WrappedCentered(ImFontPtr font, float size, Vector2 center, float maxW, Vector4 col, string text)
    {
        var lines = Wrap(font, size, text, maxW);
        // shrink for words wider than the tile
        var widest = lines.Count == 0 ? 0 : lines.Max(l => Measure(font, size, l).X);
        if (widest > maxW)
        {
            size = MathF.Max(size * maxW / widest, size * 0.5f);
            lines = Wrap(font, size, text, maxW);
        }
        var lineH = size * 1.1f;
        var y = center.Y - lineH * lines.Count / 2f;
        foreach (var l in lines)
        {
            var m = Measure(font, size, l);
            Text(font, size, new Vector2(center.X - m.X / 2f, y), col, l);
            y += lineH;
        }
    }

    static string Ellipsis(ImFontPtr font, float size, string s, float maxW)
    {
        if (Measure(font, size, s).X <= maxW) return s;
        var n = s.Length;
        while (n > 1 && Measure(font, size, s[..n] + "...").X > maxW) n--;
        return s[..n].TrimEnd() + "...";
    }

    static bool Opt(WatchWidget w, string key) => w.Options.TryGetValue(key, out var v) && v == "true";

    // tile background
    static void Tile(Frame f, Vector2 min, Vector2 max, Vector4? fill = null, Vector4? border = null)
    {
        var dl = ImGui.GetWindowDrawList();
        var r = f.Cell * 0.12f;
        var bg = fill ?? UiTheme.WithAlpha(f.T.Panel, f.T.PanelAlpha);
        dl.AddRectFilled(min, max, U32(bg), r);
        dl.AddRect(min, max, U32(border ?? f.T.PanelBorder), r, ImDrawFlags.None, MathF.Max(1f, f.Cell * 0.012f));
    }

    static void Bar(Frame f, Vector2 min, Vector2 max, float frac, Vector4 col)
    {
        var dl = ImGui.GetWindowDrawList();
        var r = (max.Y - min.Y) / 2f;
        dl.AddRectFilled(min, max, U32(UiTheme.Mix(f.T.Panel, f.T.Text, 0.15f)), r);
        if (frac > 0) dl.AddRectFilled(min, new Vector2(min.X + (max.X - min.X) * Math.Clamp(frac, 0f, 1f), max.Y), U32(col), r);
    }

    // label top-left, value centered, sub bottom-left
    static void StatTile(Frame f, Vector2 min, Vector2 max, string label, string value, Vector4 valueCol, string? sub)
    {
        Tile(f, min, max);
        var pad = f.Cell * 0.09f;
        var w = max.X - min.X - pad * 2;
        var h = max.Y - min.Y;
        var small = f.Cell * 0.14f;
        Text(f.Fonts.Regular, small, min + new Vector2(pad, pad * 0.8f), f.T.TextMuted, label);
        var big = Fit(f.Fonts.Bold, MathF.Min(h * 0.42f, f.Cell * 0.5f), w, value, f.Cell * 0.12f);
        var center = new Vector2((min.X + max.X) / 2f, min.Y + h * 0.52f);
        Centered(f.Fonts.Bold, big, center, valueCol, value);
        if (sub != null)
        {
            var s = Fit(f.Fonts.Regular, small, w, sub, f.Cell * 0.09f);
            Text(f.Fonts.Regular, s, new Vector2(min.X + pad, max.Y - pad * 0.8f - s), f.T.TextMuted, sub);
        }
    }

    void DrawTime(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        var now = DateTime.Now;
        var h12 = Opt(w, WatchCatalog.OptFormat12);
        var sec = Opt(w, WatchCatalog.OptSeconds);
        var text = now.ToString(h12 ? (sec ? "h:mm:ss" : "h:mm") : (sec ? "HH:mm:ss" : "HH:mm"), Inv);
        var suffix = h12 ? (now.Hour < 12 ? "AM" : "PM") : null;
        var pad = f.Cell * 0.08f;
        var innerW = max.X - min.X - pad * 2;
        var smallSize = f.Cell * 0.16f;
        var suffixW = suffix == null ? 0 : Measure(f.Fonts.Regular, smallSize, suffix).X + pad * 0.5f;
        var size = Fit(f.Fonts.Bold, (max.Y - min.Y) * 0.62f, innerW - suffixW, text, f.Cell * 0.15f);
        var m = Measure(f.Fonts.Bold, size, text);
        var x = (min.X + max.X - m.X - suffixW) / 2f;
        var y = (min.Y + max.Y - m.Y) / 2f;
        Text(f.Fonts.Bold, size, new Vector2(x, y), f.T.Text, text);
        if (suffix != null) Text(f.Fonts.Regular, smallSize, new Vector2(x + m.X + pad * 0.5f, y + m.Y - smallSize * 1.15f), f.T.TextMuted, suffix);
    }

    static void DrawDate(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        var now = DateTime.Now;
        var wide = w.W >= 2;
        var line1 = wide ? now.ToString("d MMMM", Ru) : now.ToString("d MMM", Ru).Replace(".", "");
        var line2 = wide ? now.ToString("dddd", Ru) : now.ToString("ddd", Ru);
        var h = max.Y - min.Y;
        var innerW = max.X - min.X - f.Cell * 0.16f;
        var s1 = Fit(f.Fonts.Bold, MathF.Min(h * 0.34f, f.Cell * 0.34f), innerW, line1, f.Cell * 0.12f);
        var s2 = Fit(f.Fonts.Regular, MathF.Min(h * 0.22f, f.Cell * 0.2f), innerW, line2, f.Cell * 0.1f);
        var total = s1 + s2 * 1.3f;
        var cx = (min.X + max.X) / 2f;
        var y = (min.Y + max.Y - total) / 2f;
        var m1 = Measure(f.Fonts.Bold, s1, line1);
        Text(f.Fonts.Bold, s1, new Vector2(cx - m1.X / 2f, y), f.T.Text, line1);
        var m2 = Measure(f.Fonts.Regular, s2, line2);
        Text(f.Fonts.Regular, s2, new Vector2(cx - m2.X / 2f, y + s1 + s2 * 0.3f), f.T.TextMuted, line2);
    }

    static void DrawFps(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        var st = f.State.Stats;
        var hz = st.DisplayHz > 0 ? st.DisplayHz : f.State.Vr.DisplayHz;
        var has = st.AppFps > 0;
        var ratio = hz > 0 && has ? st.AppFps / hz : 0f;
        var col = !has ? f.T.TextMuted : ratio >= 0.95f ? f.T.Good : ratio >= 0.8f ? f.T.Warn : f.T.Bad;
        var value = has ? st.AppFps.ToString("0", Inv) : "--";
        switch (ViewOf(w))
        {
            case MetricView.Graph:
                GraphTile(f, min, max, "FPS", value, col, Series(f, HistoryKeys.Fps), hz > 0 ? hz * 1.1f : 120f);
                break;
            case MetricView.Bar:
                BarTile(f, min, max, "FPS", value, col, hz > 0 ? ratio : 0f);
                break;
            default:
                StatTile(f, min, max, "FPS", value, col, hz > 0 ? $"из {hz:0}" : null);
                break;
        }
    }

    static void DrawFrameTime(Frame f, Vector2 min, Vector2 max)
    {
        var st = f.State.Stats;
        var hz = st.DisplayHz > 0 ? st.DisplayHz : f.State.Vr.DisplayHz;
        var budget = hz > 0 ? 1000f / hz : 0f;
        var has = st.GpuMs > 0 || st.CpuMs > 0;
        var worst = MathF.Max(st.GpuMs, st.CpuMs);
        var col = !has || budget <= 0 ? (has ? f.T.Text : f.T.TextMuted) : worst <= budget * 0.85f ? f.T.Good : worst <= budget ? f.T.Warn : f.T.Bad;
        StatTile(f, min, max, "Кадр, мс", has ? st.GpuMs.ToString("0.0", Inv) : "--", col, has ? $"GPU, CPU {st.CpuMs:0.0}" : null);
    }

    static void DrawReproj(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        var st = f.State.Stats;
        var has = st.DisplayHz > 0 || st.AppFps > 0;
        var p = st.ReprojectionPct;
        var col = !has ? f.T.TextMuted : p < 5f ? f.T.Good : p < 10f ? f.T.Warn : f.T.Bad;
        var value = has ? $"{p:0}%" : "--";
        switch (ViewOf(w))
        {
            case MetricView.Graph:
                GraphTile(f, min, max, "Репроекция", value, col, Series(f, HistoryKeys.Reproj), 30f);
                break;
            case MetricView.Bar:
                BarTile(f, min, max, "Репроекция", value, col, p / 30f);
                break;
            default:
                StatTile(f, min, max, "Репроекция", value, col, has ? $"проп. {st.DroppedPerSec}/с" : null);
                break;
        }
    }

    // pc metrics

    enum MetricView { Number, Bar, Graph }

    static MetricView ViewOf(WatchWidget w) =>
        w.Options.TryGetValue(WatchCatalog.OptView, out var v) ? v switch { "bar" => MetricView.Bar, "graph" => MetricView.Graph, _ => MetricView.Number } : MetricView.Number;

    static float[]? Series(Frame f, string key) => f.State.History.Series.TryGetValue(key, out var s) ? s : null;

    // label, value, bar fraction, color, history key and scale
    sealed record Metric(string Label, string Value, string? Sub, float Frac, Vector4 Color, string? HistoryKey, float HistMax, bool Has);

    static Vector4 Level(Frame f, float v, float warn, float bad) => v >= bad ? f.T.Bad : v >= warn ? f.T.Warn : f.T.Good;

    static Metric MetricFor(Frame f, string type)
    {
        var pc = f.State.Pc;
        switch (type)
        {
            case WatchCatalog.Cpu:
            {
                var has = !float.IsNaN(pc.CpuPct);
                return new Metric("CPU", has ? $"{pc.CpuPct:0}%" : "--", null, has ? pc.CpuPct / 100f : 0, has ? Level(f, pc.CpuPct, 85, 95) : f.T.TextMuted, HistoryKeys.Cpu, 100f, has);
            }
            case WatchCatalog.Gpu:
            {
                var has = !float.IsNaN(pc.GpuPct);
                return new Metric("GPU", has ? $"{pc.GpuPct:0}%" : "--", null, has ? pc.GpuPct / 100f : 0, has ? Level(f, pc.GpuPct, 90, 97) : f.T.TextMuted, HistoryKeys.Gpu, 100f, has);
            }
            case WatchCatalog.Ram:
            {
                var has = !float.IsNaN(pc.RamUsedGb) && pc.RamTotalGb > 0;
                var pct = has ? pc.RamUsedGb / pc.RamTotalGb * 100f : 0;
                return new Metric("RAM", has ? $"{pc.RamUsedGb:0.0} ГБ" : "--", has ? $"из {pc.RamTotalGb:0.#} ГБ" : null, pct / 100f, has ? Level(f, pct, 85, 95) : f.T.TextMuted, HistoryKeys.Ram, 100f, has);
            }
            case WatchCatalog.Vram:
            {
                var has = !float.IsNaN(pc.VramUsedGb) && pc.VramTotalGb > 0;
                var pct = has ? pc.VramUsedGb / pc.VramTotalGb * 100f : 0;
                return new Metric("VRAM", has ? $"{pc.VramUsedGb:0.0} ГБ" : "--", has ? $"из {pc.VramTotalGb:0.#} ГБ" : null, pct / 100f, has ? Level(f, pct, 85, 95) : f.T.TextMuted, HistoryKeys.Vram, 100f, has);
            }
            case WatchCatalog.GpuTemp:
            {
                var has = !float.IsNaN(pc.GpuTempC);
                return new Metric("GPU °C", has ? $"{pc.GpuTempC:0}°" : "--", null, has ? pc.GpuTempC / 100f : 0, has ? Level(f, pc.GpuTempC, 80, 87) : f.T.TextMuted, HistoryKeys.GpuTemp, 100f, has);
            }
            default:
            {
                var has = !float.IsNaN(pc.GpuPowerW);
                return new Metric("GPU Вт", has ? $"{pc.GpuPowerW:0}" : "--", has ? "ватт" : null, 0, has ? f.T.Text : f.T.TextMuted, null, 0, has);
            }
        }
    }

    static void DrawMetric(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        var m = MetricFor(f, w.Type);
        if (!m.Has)
        {
            StatTile(f, min, max, m.Label, "нет данных", f.T.TextMuted, null);
            return;
        }
        var view = ViewOf(w);
        if (view == MetricView.Graph && m.HistoryKey != null) GraphTile(f, min, max, m.Label, m.Value, m.Color, Series(f, m.HistoryKey), m.HistMax);
        else if (view == MetricView.Bar && m.HistoryKey != null) BarTile(f, min, max, m.Label, m.Value, m.Color, m.Frac);
        else StatTile(f, min, max, m.Label, m.Value, m.Color, m.Sub);
    }

    static void BarTile(Frame f, Vector2 min, Vector2 max, string label, string value, Vector4 col, float frac)
    {
        StatTile(f, min, max, label, value, col, null);
        var pad = f.Cell * 0.09f;
        var barH = f.Cell * 0.06f;
        Bar(f, new Vector2(min.X + pad, max.Y - pad - barH), new Vector2(max.X - pad, max.Y - pad), frac, col == f.T.Text ? f.T.Good : col);
    }

    // label top-left, value top-right, 60 s bars below
    static void GraphTile(Frame f, Vector2 min, Vector2 max, string label, string value, Vector4 col, float[]? series, float maxV)
    {
        Tile(f, min, max);
        var pad = f.Cell * 0.09f;
        var small = f.Cell * 0.14f;
        var tall = max.Y - min.Y > f.Cell * 1.5f;
        var valueSize = tall ? f.Cell * 0.3f : small * 1.5f;
        Text(f.Fonts.Regular, small, min + new Vector2(pad, pad * 0.8f), f.T.TextMuted, label);
        var vw = Measure(f.Fonts.Bold, valueSize, value).X;
        Text(f.Fonts.Bold, valueSize, new Vector2(max.X - pad - vw, min.Y + pad * 0.5f), col, value);
        var top = min.Y + pad * 0.6f + MathF.Max(small * 1.3f, valueSize * 1.1f);
        Graph(f, new Vector2(min.X + pad, top), new Vector2(max.X - pad, max.Y - pad), series, maxV, col == f.T.Text ? f.T.Good : col);
    }

    static void Graph(Frame f, Vector2 min, Vector2 max, float[]? series, float maxV, Vector4 col)
    {
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, U32(UiTheme.Mix(f.T.Panel, f.T.Text, 0.06f)), f.Cell * 0.04f);
        if (series == null || series.Length == 0 || maxV <= 0)
        {
            Centered(f.Fonts.Regular, f.Cell * 0.11f, (min + max) / 2f, f.T.TextMuted, "нет истории");
            return;
        }
        var n = series.Length;
        var bw = (max.X - min.X) / n;
        var h = max.Y - min.Y;
        for (var i = 0; i < n; i++)
        {
            var v = series[i];
            if (float.IsNaN(v)) continue;
            var frac = Math.Clamp(v / maxV, 0f, 1f);
            var x0 = min.X + i * bw;
            var top = max.Y - MathF.Max(1f, h * frac);
            dl.AddRectFilled(new Vector2(x0, top), new Vector2(x0 + bw * 0.8f, max.Y), U32(UiTheme.WithAlpha(col, i == n - 1 ? 1f : 0.55f)));
        }
    }

    // now playing + transport buttons
    void DrawMedia(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        var m = f.State.Media;
        var pad = f.Cell * 0.08f;
        var innerW = max.X - min.X - pad * 2;
        if (!m.HasSession)
        {
            Text(f.Fonts.Regular, f.Cell * 0.14f, min + new Vector2(pad, pad * 0.8f), f.T.TextMuted, "Медиа");
            WrappedCentered(f.Fonts.Regular, f.Cell * 0.15f, (min + max) / 2f, innerW, f.T.TextMuted, "нет воспроизведения");
            return;
        }
        var titleSize = f.Cell * 0.17f;
        var subSize = f.Cell * 0.13f;
        var y = min.Y + pad * 0.8f;
        var textX = min.X + pad;
        var textW = innerW;
        var buttons = f.State.Watch.Clickable;
        var bh = f.Cell * 0.3f;
        var art = Gfx.UiImages.Ref(m.Art);
        if (art.HasValue)
        {
            // album art left of the text
            var textH = titleSize * 1.15f + subSize * 1.2f + f.Cell * 0.11f;
            var side = MathF.Min(textH, max.Y - min.Y - pad * 2 - (buttons ? bh + pad * 0.5f : 0));
            if (side >= f.Cell * 0.25f)
            {
                var amin = new Vector2(min.X + pad, y);
                var amax = amin + new Vector2(side, side);
                ImGui.GetWindowDrawList().AddImageRounded(art.Value, amin, amax, Vector2.Zero, Vector2.One, U32(new Vector4(1, 1, 1, 1)), f.Cell * 0.06f);
                textX = amax.X + pad * 0.7f;
                textW = max.X - pad - textX;
            }
        }
        Text(f.Fonts.Bold, titleSize, new Vector2(textX, y), f.T.Text, Ellipsis(f.Fonts.Bold, titleSize, m.Title, textW));
        y += titleSize * 1.15f;
        Text(f.Fonts.Regular, subSize, new Vector2(textX, y), f.T.TextMuted, Ellipsis(f.Fonts.Regular, subSize, m.Artist, textW));
        y += subSize * 1.2f;
        var src = m.Source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? m.Source[..^4] : m.Source;
        Text(f.Fonts.Regular, f.Cell * 0.11f, new Vector2(textX, y), UiTheme.Mix(f.T.TextMuted, f.T.Panel, 0.3f), Ellipsis(f.Fonts.Regular, f.Cell * 0.11f, src, textW));
        if (!buttons) return;

        var gap = pad * 0.5f;
        // stop all fits from 2 cells wide
        var hasStop = f.Backend.Actions.Get(ActionIds.MediaStopAll) != null && (innerW - gap * 3) / 4f >= f.Cell * 0.36f;
        var n = hasStop ? 4 : 3;
        var bw = (innerW - gap * (n - 1)) / n;
        var by = max.Y - pad - bh;
        var glyphs = f.Fonts.HasIcons
            ? new[] { "", m.Playing ? "" : "", "" }
            : new[] { "|<", m.Playing ? "||" : ">", ">|" };
        // order: prev, play, stop, next; -1 = stop
        var slots = hasStop ? new[] { 0, 1, -1, 2 } : new[] { 0, 1, 2 };
        var ids = hasStop
            ? new[] { ActionIds.MediaPrevious, ActionIds.MediaPlayPause, ActionIds.MediaStopAll, ActionIds.MediaNext }
            : new[] { ActionIds.MediaPrevious, ActionIds.MediaPlayPause, ActionIds.MediaNext };
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < n; i++)
        {
            var bmin = new Vector2(min.X + pad + i * (bw + gap), by);
            var bmax = bmin + new Vector2(bw, bh);
            ImGui.PushID(i);
            var (clicked, hovered, held) = Hit(f, "##m", bmin, bmax);
            ImGui.PopID();
            var fill = held ? f.T.Accent : UiTheme.Mix(f.T.Panel, f.T.Text, hovered ? 0.16f : 0.08f);
            dl.AddRectFilled(bmin, bmax, U32(fill), f.Cell * 0.07f);
            var col = held ? f.T.AccentText : f.T.Text;
            if (slots[i] < 0)
            {
                // stop: outline square, glyph weight
                var sq = bh * 0.2f;
                var cen = (bmin + bmax) / 2f;
                dl.AddRect(cen - new Vector2(sq, sq), cen + new Vector2(sq, sq), U32(col), sq * 0.15f, ImDrawFlags.None, MathF.Max(1.5f, bh * 0.05f));
            }
            else
            {
                var font = f.Fonts.HasIcons ? f.Fonts.Icons : f.Fonts.Bold;
                Centered(font, bh * (f.Fonts.HasIcons ? 0.55f : 0.5f), (bmin + bmax) / 2f, col, glyphs[slots[i]]);
            }
            if (clicked) f.Backend.Actions.Invoke(ids[i]);
        }
    }

    static Vector4 BatteryColor(Frame f, float pct) => pct <= 0.1f ? f.T.Bad : pct <= 0.2f ? f.T.Warn : f.T.Text;

    static BatteryInfo? Battery(Frame f, BatteryDevice d) => f.State.Batteries.FirstOrDefault(b => b.Device == d);

    static void DrawBattery(Frame f, Vector2 min, Vector2 max, BatteryDevice device, string fallbackName)
    {
        var b = Battery(f, device);
        var name = b?.Name ?? fallbackName;
        if (b == null)
        {
            StatTile(f, min, max, name, "нет данных", f.T.TextMuted, null);
            return;
        }
        var col = BatteryColor(f, b.Percent);
        StatTile(f, min, max, name, $"{b.Percent * 100f:0}%", col, b.Charging ? "заряжается" : null);
        var pad = f.Cell * 0.09f;
        var barH = f.Cell * 0.05f;
        var yTop = max.Y - pad * 0.8f - barH;
        if (b.Charging) yTop -= f.Cell * 0.14f + pad * 0.4f;
        Bar(f, new Vector2(min.X + pad, yTop), new Vector2(max.X - pad, yTop + barH), b.Percent, col == f.T.Text ? f.T.Good : col);
    }

    static void DrawBatteries(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        var rows = new[]
        {
            (BatteryDevice.Hmd, w.W >= 2 ? "Шлем" : "Шлем"),
            (BatteryDevice.LeftController, w.W >= 2 ? "Левый" : "Лев."),
            (BatteryDevice.RightController, w.W >= 2 ? "Правый" : "Прав."),
        };
        var pad = f.Cell * 0.08f;
        var innerW = max.X - min.X - pad * 2;
        var rowH = (max.Y - min.Y - pad * 2) / rows.Length;
        var size = MathF.Min(f.Cell * 0.15f, rowH * 0.5f);
        var y = min.Y + pad;
        foreach (var (device, name) in rows)
        {
            var b = Battery(f, device);
            var col = b == null ? f.T.TextMuted : BatteryColor(f, b.Percent);
            var pctText = b == null ? "нет" : $"{b.Percent * 100f:0}%" + (b.Charging ? " +" : "");
            var pctW = Measure(f.Fonts.Bold, size, pctText).X;
            if (w.W >= 2)
            {
                var textY = y + (rowH - size) / 2f;
                Text(f.Fonts.Regular, size, new Vector2(min.X + pad, textY), f.T.TextMuted, name);
                Text(f.Fonts.Bold, size, new Vector2(max.X - pad - pctW, textY), col, pctText);
                var nameW = Measure(f.Fonts.Regular, size, "Правый").X + pad;
                var barH = MathF.Max(3f, rowH * 0.22f);
                Bar(f, new Vector2(min.X + pad + nameW, y + (rowH - barH) / 2f), new Vector2(max.X - pad - pctW - pad * 0.6f, y + (rowH + barH) / 2f),
                    b?.Percent ?? 0, col == f.T.Text ? f.T.Good : col);
            }
            else
            {
                var textY = y + rowH * 0.08f;
                Text(f.Fonts.Regular, size, new Vector2(min.X + pad, textY), f.T.TextMuted, name);
                Text(f.Fonts.Bold, size, new Vector2(max.X - pad - pctW, textY), col, pctText);
                var barH = MathF.Max(2f, rowH * 0.14f);
                var barY = y + rowH - barH - rowH * 0.12f;
                Bar(f, new Vector2(min.X + pad, barY), new Vector2(min.X + pad + innerW, barY + barH), b?.Percent ?? 0, col == f.T.Text ? f.T.Good : col);
            }
            y += rowH;
        }
    }

    // interactive hit area over a tile
    static (bool Clicked, bool Hovered, bool Held) Hit(Frame f, string id, Vector2 min, Vector2 max)
    {
        if (!f.Interactive) return (false, false, false);
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton(id, max - min);
        return (clicked, ImGui.IsItemHovered(), ImGui.IsItemActive());
    }

    static void ButtonFace(Frame f, Vector2 min, Vector2 max, bool active, bool hovered, bool held, out Vector4 textCol)
    {
        var fill = active ? UiTheme.Mix(f.T.Panel, f.T.Accent, 0.75f) : UiTheme.WithAlpha(f.T.Panel, f.T.PanelAlpha);
        if (held) fill = f.T.Accent;
        else if (hovered) fill = UiTheme.Mix(fill, f.T.Text, 0.1f);
        var border = active || held ? f.T.Accent : f.T.PanelBorder;
        Tile(f, min, max, fill, border);
        textCol = active || held ? f.T.AccentText : f.T.Text;
    }

    void DrawActionButton(Frame f, Vector2 min, Vector2 max, string actionId)
    {
        var actions = f.Backend.Actions;
        var action = actions.Get(actionId);
        var title = WatchCatalog.Title(WatchCatalog.ButtonType(actionId), actions);
        var isReset = actionId == ActionIds.ResetAll;
        var undo = isReset && f.State.ResetUndoAvailable ? actions.Get(ActionIds.UndoReset) : null;
        if (undo != null)
        {
            title = string.IsNullOrWhiteSpace(undo.Title) ? "Вернуть" : undo.Title;
            action = undo;
        }
        var active = action?.IsActive?.Invoke() ?? false;
        var isKeyboard = actionId == ActionIds.ToggleKeyboard;
        if (isKeyboard && f.Interactive) ImGui.SetNextItemAllowOverlap();
        var (clicked, hovered, held) = Hit(f, "##btn", min, max);
        // release after hold is not undo
        var afterHold = undo != null && _holdFired;
        if (afterHold && !held) _holdFired = false;
        ButtonFace(f, min, max, active, hovered, held && !isReset, out var textCol);
        if (action == null) textCol = f.T.TextMuted;

        var size = f.Cell * 0.17f;
        var center = new Vector2((min.X + max.X) / 2f, (min.Y + max.Y) / 2f);
        var innerW = max.X - min.X - f.Cell * 0.16f;

        if (isReset && undo == null)
        {
            // hold 1 s
            var progress = 0f;
            if (held)
            {
                if (_holdStart < 0) _holdStart = f.Time;
                progress = (float)((f.Time - _holdStart) / HoldSeconds);
                if (progress >= 1f && !_holdFired)
                {
                    _holdFired = true;
                    action?.Invoke();
                }
            }
            else
            {
                _holdStart = -1;
                _holdFired = false;
            }
            WrappedCentered(f.Fonts.Bold, size, center - new Vector2(0, f.Cell * 0.08f), innerW, textCol, title);
            var hint = progress > 0 ? (progress >= 1f ? "сброшено" : "держи...") : "держать 1 с";
            var hs = f.Cell * 0.12f;
            Centered(f.Fonts.Regular, hs, new Vector2(center.X, max.Y - f.Cell * 0.2f), f.T.TextMuted, hint);
            var pad = f.Cell * 0.09f;
            var barH = f.Cell * 0.05f;
            Bar(f, new Vector2(min.X + pad, max.Y - pad - barH), new Vector2(max.X - pad, max.Y - pad), progress, f.T.Accent);
            return;
        }

        if (isKeyboard)
        {
            if (KeyboardReset(f, min, max)) clicked = false;
            center.Y = min.Y + (max.Y - min.Y) * 0.68f;
        }
        if (afterHold) clicked = false;
        if (clicked && action != null) action.Invoke();
        WrappedCentered(f.Fonts.Bold, size, center, innerW, textCol, title);
    }

    // corner reset circle
    bool KeyboardReset(Frame f, Vector2 min, Vector2 max)
    {
        var half = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
        var r = half * 0.42f;
        var c = new Vector2(max.X - half * 0.5f, min.Y + half * 0.5f);
        var (clicked, hovered, held) = Hit(f, "##kbreset", c - new Vector2(r), c + new Vector2(r));
        var inside = Vector2.Distance(ImGui.GetMousePos(), c) <= r;
        hovered &= inside;
        clicked &= inside;
        var dl = ImGui.GetWindowDrawList();
        var fill = held && inside ? f.T.Accent : UiTheme.Mix(f.T.Panel, f.T.Text, hovered ? 0.22f : 0.1f);
        dl.AddCircleFilled(c, r, U32(fill), 32);
        dl.AddCircle(c, r, U32(hovered ? f.T.Accent : f.T.PanelBorder), 32, MathF.Max(1f, r * 0.06f));
        // reset arrow
        var col = U32(held && inside ? f.T.AccentText : f.T.Text);
        var ar = r * 0.52f;
        var th = MathF.Max(1.5f, r * 0.13f);
        const float a0 = -MathF.PI * 0.35f, a1 = MathF.PI * 1.25f;
        dl.PathArcTo(c, ar, a0, a1, 24);
        dl.PathStroke(col, ImDrawFlags.None, th);
        var rad = new Vector2(MathF.Cos(a0), MathF.Sin(a0));
        var tan = new Vector2(MathF.Sin(a0), -MathF.Cos(a0));
        var tip = c + rad * ar;
        var hs = th * 2f;
        dl.AddTriangleFilled(tip + tan * hs, tip + rad * hs, tip - rad * hs, col);

        if (hovered)
        {
            if (_kbHoverStart < 0) _kbHoverStart = f.Time;
            if (f.Time - _kbHoverStart >= 2.0) ImGui.SetTooltip("Сброс позиции клавиатуры");
        }
        else _kbHoverStart = -1;
        if (clicked) f.Backend.Actions.Invoke(ActionIds.ResetKeyboard);
        return hovered || held;
    }

    void DrawAddWindow(Frame f, Vector2 min, Vector2 max)
    {
        var (clicked, hovered, held) = Hit(f, "##add", min, max);
        ButtonFace(f, min, max, false, hovered, held, out var textCol);
        if (clicked) PickerOpen = true;
        var h = max.Y - min.Y;
        var cx = (min.X + max.X) / 2f;
        Centered(f.Fonts.Bold, h * 0.4f, new Vector2(cx, min.Y + h * 0.36f), textCol, "+");
        var size = f.Cell * 0.15f;
        WrappedCentered(f.Fonts.Bold, size, new Vector2(cx, max.Y - h * 0.24f), max.X - min.X - f.Cell * 0.14f, textCol, "Добавить окно");
    }

    void DrawSelected(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        var s = f.State;
        var ov = s.SelectedOverlayId == null ? null : s.Overlays.FirstOrDefault(o => o.Id == s.SelectedOverlayId);
        var pad = f.Cell * 0.08f;
        var titleSize = f.Cell * 0.16f;
        var innerW = max.X - min.X - pad * 2;
        if (ov == null)
        {
            Text(f.Fonts.Regular, f.Cell * 0.14f, min + new Vector2(pad, pad * 0.8f), f.T.TextMuted, "Выбранное окно");
            WrappedCentered(f.Fonts.Regular, f.Cell * 0.15f, (min + max) / 2f, innerW, f.T.TextMuted, "Наведи лазер на окно");
            return;
        }
        Text(f.Fonts.Bold, titleSize, min + new Vector2(pad, pad * 0.7f), f.T.Text, Ellipsis(f.Fonts.Bold, titleSize, ov.Title, innerW));

        var hand = ov.Anchor is AnchorKind.LeftHand or AnchorKind.RightHand;
        var canDist = !hand;
        var b = f.Backend;
        var actions = b.Actions;
        var items = new (string Label, bool Enabled, bool Active, Action Act)[]
        {
            ("Прозр -", ov.Alpha > Limits.AlphaMin, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Alpha: Math.Clamp(ov.Alpha - 0.1f, Limits.AlphaMin, Limits.AlphaMax)))),
            ("Прозр +", ov.Alpha < Limits.AlphaMax, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Alpha: Math.Clamp(ov.Alpha + 0.1f, Limits.AlphaMin, Limits.AlphaMax)))),
            ("Разм -", ov.WidthMeters > Limits.WidthMin, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, WidthMeters: Math.Clamp(ov.WidthMeters / 1.1f, Limits.WidthMin, Limits.WidthMax)))),
            ("Разм +", ov.WidthMeters < Limits.WidthMax, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, WidthMeters: Math.Clamp(ov.WidthMeters * 1.1f, Limits.WidthMin, Limits.WidthMax)))),
            ("Ближе", canDist, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Position: ov.Placement.Position + new Vector3(0, 0, 0.1f)))),
            ("Дальше", canDist, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Position: ov.Placement.Position - new Vector3(0, 0, 0.1f)))),
            ("Изгиб -", ov.Curvature > Limits.CurvatureMin, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Curvature: Math.Clamp(ov.Curvature - 0.1f, Limits.CurvatureMin, Limits.CurvatureMax)))),
            ("Изгиб +", ov.Curvature < Limits.CurvatureMax, false, () => b.UpdateOverlay(new OverlayPatch(ov.Id, Curvature: Math.Clamp(ov.Curvature + 0.1f, Limits.CurvatureMin, Limits.CurvatureMax)))),
            ("Замок", true, ov.Locked, () => { if (!actions.Invoke(ActionIds.SelectedLock)) b.UpdateOverlay(new OverlayPatch(ov.Id, Locked: !ov.Locked)); }),
            ("Сквозь", true, ov.ClickThrough, () => { if (!actions.Invoke(ActionIds.SelectedClickThrough)) b.UpdateOverlay(new OverlayPatch(ov.Id, ClickThrough: !ov.ClickThrough)); }),
            ("На руку", true, hand, () =>
            {
                if (actions.Invoke(ActionIds.SelectedToHand)) return;
                if (hand) b.DetachToWorld(ov.Id);
                else b.UpdateOverlay(new OverlayPatch(ov.Id, Anchor: s.Watch.Hand == AnchorKind.LeftHand ? AnchorKind.RightHand : AnchorKind.LeftHand));
            }),
            ("Закрыть", true, false, () => { if (!actions.Invoke(ActionIds.SelectedClose)) b.RemoveOverlay(ov.Id); }),
        };

        var top = min.Y + pad * 0.7f + titleSize + pad * 0.6f;
        var areaW = max.X - min.X - pad * 2;
        var areaH = max.Y - top - pad;
        var cols = w.W >= 4 ? 6 : w.W >= 3 ? 4 : w.W == 2 ? 4 : 2;
        var rows = (items.Length + cols - 1) / cols;
        var g = f.Cell * 0.04f;
        var bw = (areaW - g * (cols - 1)) / cols;
        var bh = (areaH - g * (rows - 1)) / rows;
        var r = f.Cell * 0.07f;
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < items.Length; i++)
        {
            var it = items[i];
            var bmin = new Vector2(min.X + pad + (i % cols) * (bw + g), top + (i / cols) * (bh + g));
            var bmax = bmin + new Vector2(bw, bh);
            ImGui.PushID(i);
            var (clicked, hovered, held) = it.Enabled ? Hit(f, "##sb", bmin, bmax) : (false, false, false);
            ImGui.PopID();
            var fill = it.Active ? UiTheme.Mix(f.T.Panel, f.T.Accent, 0.75f) : UiTheme.Mix(f.T.Panel, f.T.Text, 0.08f);
            if (held) fill = f.T.Accent;
            else if (hovered) fill = UiTheme.Mix(fill, f.T.Text, 0.1f);
            dl.AddRectFilled(bmin, bmax, U32(fill), r);
            var col = !it.Enabled ? f.T.TextMuted : it.Active || held ? f.T.AccentText : f.T.Text;
            var size = Fit(f.Fonts.Bold, MathF.Min(bh * 0.42f, f.Cell * 0.14f), bw - g * 2, it.Label, f.Cell * 0.08f);
            Centered(f.Fonts.Bold, size, (bmin + bmax) / 2f, col, it.Label);
            if (clicked) it.Act();
        }
    }

    // toggles WatchSettings.Locked
    void DrawWatchLock(Frame f, Vector2 min, Vector2 max)
    {
        var w = f.State.Watch;
        var (clicked, hovered, held) = Hit(f, "##lock", min, max);
        ButtonFace(f, min, max, w.Locked, hovered, held, out var textCol);
        if (clicked) f.Backend.SetWatch(w with { Locked = !w.Locked });
        var center = (min + max) / 2f;
        var innerW = max.X - min.X - f.Cell * 0.16f;
        WrappedCentered(f.Fonts.Bold, f.Cell * 0.17f, center - new Vector2(0, f.Cell * 0.07f), innerW, textCol, "Замок");
        var sub = w.Locked ? "часы закреплены" : "можно двигать";
        var subCol = w.Locked ? textCol : f.T.TextMuted;
        Centered(f.Fonts.Regular, Fit(f.Fonts.Regular, f.Cell * 0.12f, innerW, sub, f.Cell * 0.08f), new Vector2(center.X, max.Y - f.Cell * 0.18f), subCol, sub);
    }

    static void Unknown(Frame f, WatchWidget w, Vector2 min, Vector2 max)
    {
        Tile(f, min, max);
        WrappedCentered(f.Fonts.Regular, f.Cell * 0.13f, (min + max) / 2f, max.X - min.X - f.Cell * 0.16f, f.T.TextMuted, "Неизвестный виджет " + w.Type);
    }

    // empty page hint
    public static void DrawEmpty(Frame f, int cols, int rows)
    {
        var w = new WatchWidget("empty", 0, 0, Math.Max(1, Math.Min(2, cols)), 1);
        var (min, max) = TileRect(f, w);
        Tile(f, min, max);
        WrappedCentered(f.Fonts.Regular, f.Cell * 0.14f, (min + max) / 2f, max.X - min.X - f.Cell * 0.16f, f.T.TextMuted, "Пусто. Добавьте виджеты в настройках, страница Часы.");
    }

    // monitors + windows list over the whole surface
    public void DrawPicker(Frame f, Vector2 size)
    {
        var s = f.State;
        var rowH = f.Cell * 0.4f;
        var fontSize = f.Cell * 0.17f;
        ImGui.SetCursorScreenPos(f.Origin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, UiTheme.WithAlpha(f.T.Panel, f.T.PanelAlpha));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, f.Cell * 0.12f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(f.Cell * 0.08f, f.Cell * 0.06f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, f.Cell * 0.02f));
        ImGui.PushFont(f.Fonts.Regular, fontSize);
        ImGui.BeginChild("##picker", size, ImGuiChildFlags.Borders | ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None);

        ImGui.PushStyleColor(ImGuiCol.Text, f.T.Accent);
        if (ImGui.Selectable("Отмена", false, ImGuiSelectableFlags.None, new Vector2(0, rowH))) PickerOpen = false;
        ImGui.PopStyleColor();

        var any = false;
        foreach (var m in s.Monitors)
        {
            if (s.Overlays.Any(o => o.Source == SourceKind.Monitor && o.SourceId == m.Id)) continue;
            any = true;
            ImGui.PushID(m.Id);
            if (ImGui.Selectable($"{m.Name}  {m.Width}x{m.Height}", false, ImGuiSelectableFlags.None, new Vector2(0, rowH)))
            {
                f.Backend.SetMonitorEnabled(m.Id, true);
                PickerOpen = false;
            }
            ImGui.PopID();
        }
        foreach (var w in s.Windows)
        {
            if (s.Overlays.Any(o => o.Source == SourceKind.Window && o.SourceId == w.Id)) continue;
            any = true;
            ImGui.PushID(w.Id);
            var title = Ellipsis(f.Fonts.Regular, fontSize, w.Title, size.X - f.Cell * 0.3f);
            if (ImGui.Selectable(title + (w.Minimized ? "  (свёрнуто)" : ""), false, ImGuiSelectableFlags.None, new Vector2(0, rowH)))
            {
                f.Backend.AddWindow(w.Id);
                PickerOpen = false;
            }
            ImGui.PopID();
        }
        if (!any)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, f.T.TextMuted);
            ImGui.TextWrapped("Всё уже добавлено");
            ImGui.PopStyleColor();
        }

        ImGui.EndChild();
        ImGui.PopFont();
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor();
    }
}
