using System.Numerics;

namespace DesktopVRMirror.Vr;

// offline outline check
static class RoomTest
{
    static List<Vector2> Arc(Vector2 c, float r, float a0, float a1, float step = 0.03f)
    {
        var n = Math.Max(2, (int)(MathF.Abs(a1 - a0) * r / step));
        return Enumerable.Range(0, n + 1).Select(i => c + r * new Vector2(MathF.Cos(a0 + (a1 - a0) * i / n), MathF.Sin(a0 + (a1 - a0) * i / n))).ToList();
    }

    static List<Vector2> Line(params Vector2[] pts)
    {
        var r = new List<Vector2>();
        for (int i = 1; i < pts.Length; i++)
        {
            var n = Math.Max(1, (int)(Vector2.Distance(pts[i - 1], pts[i]) / 0.03f));
            for (int k = 0; k < n; k++) r.Add(Vector2.Lerp(pts[i - 1], pts[i], k / (float)n));
        }
        r.Add(pts[^1]);
        return r;
    }

    public static int Run(string png)
    {
        // open square, missing left side
        var sq = Line(new(0, 0), new(2, 0), new(2, 2), new(0, 2));
        // full circle on the right side
        var circle = Arc(new(2, 1), 0.5f, 0, MathF.PI * 2);
        // arc from the top side out and back
        var bump = Arc(new(1, 2), 0.4f, 0, MathF.PI);
        var cases = new List<(string Name, List<List<Vector2>> Strokes)>
        {
            ("square", new() { sq }),
            ("square+circle", new() { sq, circle }),
            ("square+circle+bump", new() { sq, circle, bump }),
        };
        var lines = new List<string>();
        using var bmp = new Bitmap(1200, 420);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(24, 26, 32));
        for (int ci = 0; ci < cases.Count; ci++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = RoomShape.Build(cases[ci].Strokes, 48);
            lines.Add($"{cases[ci].Name}: loops {r.Loops.Count}, segments {r.Segments}, area {r.Area:0.000} m2, {sw.ElapsedMilliseconds} ms");
            PointF P(Vector2 v) => new(ci * 400 + 60 + v.X * 120, 360 - v.Y * 120);
            using var strokePen = new Pen(Color.FromArgb(90, 120, 160, 255), 1);
            foreach (var s in cases[ci].Strokes) g.DrawLines(strokePen, s.Select(P).ToArray());
            using var pen = new Pen(Color.White, 2);
            foreach (var l in r.Loops)
            {
                g.DrawPolygon(pen, l.Select(P).ToArray());
                foreach (var v in l) g.FillEllipse(Brushes.Orange, P(v).X - 2.5f, P(v).Y - 2.5f, 5, 5);
            }
        }
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        File.WriteAllLines(Path.ChangeExtension(png, ".txt"), lines);
        Outline(Path.ChangeExtension(png, ".outline.png"), cases[^1].Strokes);
        return 0;
    }

    // floor line texture on dark
    static void Outline(string png, List<List<Vector2>> strokes)
    {
        var r = RoomShape.Build(strokes, 48);
        var segs = r.Loops.SelectMany(l => l.Select((v, i) => (v, l[(i + 1) % l.Count]))).ToList();
        var (px, w, h, _, _) = RoomBounds.OutlinePixels(segs);
        using var bmp = new Bitmap(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var a = px[(y * w + x) * 4 + 3];
                bmp.SetPixel(x, y, Color.FromArgb(24 + a * 231 / 255, 26 + a * 229 / 255, 32 + a * 223 / 255));
            }
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
    }
}
