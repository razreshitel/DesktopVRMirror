using System.Numerics;

namespace DesktopVRMirror.Vr;

// strokes to outline, raster union
static class RoomShape
{
    public const float Cell = 0.02f;
    const int MaxSide = 1500;
    const float MinLoopArea = 0.02f;

    public sealed record Result(IReadOnlyList<IReadOnlyList<Vector2>> Loops, float Area, int Segments)
    {
        public static readonly Result Empty = new(Array.Empty<IReadOnlyList<Vector2>>(), 0, 0);
    }

    // points are (x, z), each stroke closed
    public static Result Build(IReadOnlyList<IReadOnlyList<Vector2>> strokes, int maxSegments)
    {
        var polys = strokes.Where(s => s.Count >= 3).ToList();
        if (polys.Count == 0) return Result.Empty;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var p in polys)
            foreach (var v in p)
            {
                minX = MathF.Min(minX, v.X);
                minZ = MathF.Min(minZ, v.Y);
                maxX = MathF.Max(maxX, v.X);
                maxZ = MathF.Max(maxZ, v.Y);
            }
        var x0 = minX - Cell * 2;
        var z0 = minZ - Cell * 2;
        var w = Math.Min(MaxSide, (int)MathF.Ceiling((maxX - x0) / Cell) + 3);
        var h = Math.Min(MaxSide, (int)MathF.Ceiling((maxZ - z0) / Cell) + 3);
        var grid = new bool[w * h];
        foreach (var p in polys) Fill(grid, w, h, x0, z0, p);
        var cells = 0;
        foreach (var b in grid) if (b) cells++;
        if (cells == 0) return Result.Empty;

        var raw = Trace(grid, w, h, x0, z0);
        var tol = Cell * 1.5f;
        List<List<Vector2>> loops;
        while (true)
        {
            loops = raw.Select(l => Simplify(l, tol)).Where(l => l.Count >= 3 && MathF.Abs(SignedArea(l)) >= MinLoopArea).ToList();
            if (loops.Sum(l => l.Count) <= maxSegments || tol > 1f) break;
            tol *= 1.4f;
        }
        // still too many: drop small islands
        loops = loops.OrderByDescending(l => MathF.Abs(SignedArea(l))).ToList();
        while (loops.Count > 1 && loops.Sum(l => l.Count) > maxSegments) loops.RemoveAt(loops.Count - 1);
        return new Result(loops, cells * Cell * Cell, loops.Sum(l => l.Count));
    }

    // nonzero winding scanline
    static void Fill(bool[] grid, int w, int h, float x0, float z0, IReadOnlyList<Vector2> poly)
    {
        var n = poly.Count;
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var v in poly)
        {
            lo = MathF.Min(lo, v.Y);
            hi = MathF.Max(hi, v.Y);
        }
        var j0 = Math.Max(0, (int)MathF.Floor((lo - z0) / Cell));
        var j1 = Math.Min(h - 1, (int)MathF.Ceiling((hi - z0) / Cell));
        var xs = new List<(float X, int Dir)>();
        for (int j = j0; j <= j1; j++)
        {
            var zc = z0 + (j + 0.5f) * Cell;
            xs.Clear();
            for (int i = 0; i < n; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % n];
                if ((a.Y <= zc) == (b.Y <= zc)) continue;
                var t = (zc - a.Y) / (b.Y - a.Y);
                xs.Add((a.X + t * (b.X - a.X), b.Y > a.Y ? 1 : -1));
            }
            if (xs.Count < 2) continue;
            xs.Sort((p, q) => p.X.CompareTo(q.X));
            var wind = 0;
            for (int k = 0; k < xs.Count - 1; k++)
            {
                wind += xs[k].Dir;
                if (wind == 0) continue;
                var i0 = Math.Max(0, (int)MathF.Ceiling((xs[k].X - x0) / Cell - 0.5f));
                var i1 = Math.Min(w - 1, (int)MathF.Floor((xs[k + 1].X - x0) / Cell - 0.5f));
                for (int i = i0; i <= i1; i++) grid[j * w + i] = true;
            }
        }
    }

    // cell borders between inside and outside
    static List<List<Vector2>> Trace(bool[] g, int w, int h, float x0, float z0)
    {
        bool In(int i, int j) => i >= 0 && j >= 0 && i < w && j < h && g[j * w + i];
        long Key(int i, int j) => (long)j * (w + 1) + i;
        Vector2 P(long k) => new(x0 + (k % (w + 1)) * Cell, z0 + (k / (w + 1)) * Cell);
        var next = new Dictionary<long, List<long>>();
        void Edge(int ai, int aj, int bi, int bj)
        {
            var k = Key(ai, aj);
            if (!next.TryGetValue(k, out var l)) next[k] = l = new List<long>(2);
            l.Add(Key(bi, bj));
        }
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                if (!g[j * w + i]) continue;
                if (!In(i, j - 1)) Edge(i, j, i + 1, j);
                if (!In(i + 1, j)) Edge(i + 1, j, i + 1, j + 1);
                if (!In(i, j + 1)) Edge(i + 1, j + 1, i, j + 1);
                if (!In(i - 1, j)) Edge(i, j + 1, i, j);
            }
        var loops = new List<List<Vector2>>();
        foreach (var start in next.Keys.ToList())
        {
            while (next[start].Count > 0)
            {
                var loop = new List<Vector2>();
                var cur = start;
                // balanced degrees: ends at start
                while (next.TryGetValue(cur, out var outs) && outs.Count > 0)
                {
                    var to = outs[^1];
                    outs.RemoveAt(outs.Count - 1);
                    loop.Add(P(cur));
                    cur = to;
                    if (cur == start) break;
                }
                if (loop.Count >= 4) loops.Add(loop);
            }
        }
        return loops;
    }

    // Douglas-Peucker on a closed loop
    static List<Vector2> Simplify(List<Vector2> loop, float tol)
    {
        var n = loop.Count;
        int far = 0;
        float best = -1;
        for (int i = 1; i < n; i++)
        {
            var d = Vector2.DistanceSquared(loop[0], loop[i]);
            if (d > best) { best = d; far = i; }
        }
        var keep = new bool[n];
        keep[0] = keep[far] = true;
        Dp(loop, 0, far, tol, keep);
        Dp(loop, far, n, tol, keep);
        var r = new List<Vector2>();
        for (int i = 0; i < n; i++) if (keep[i]) r.Add(loop[i]);
        return r;
    }

    static void Dp(List<Vector2> pts, int a, int b, float tol, bool[] keep)
    {
        var n = pts.Count;
        var stack = new Stack<(int S, int E)>();
        stack.Push((a, b));
        while (stack.Count > 0)
        {
            var (s, e) = stack.Pop();
            if (e - s < 2) continue;
            var p0 = pts[s];
            var p1 = pts[e % n];
            int idx = -1;
            var md = tol;
            for (int i = s + 1; i < e; i++)
            {
                var d = SegDist(pts[i], p0, p1);
                if (d > md) { md = d; idx = i; }
            }
            if (idx < 0) continue;
            keep[idx] = true;
            stack.Push((s, idx));
            stack.Push((idx, e));
        }
    }

    public static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var l2 = ab.LengthSquared();
        var t = l2 < 1e-12f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    public static float SignedArea(IReadOnlyList<Vector2> l)
    {
        float s = 0;
        for (int i = 0; i < l.Count; i++)
        {
            var a = l[i];
            var b = l[(i + 1) % l.Count];
            s += a.X * b.Y - b.X * a.Y;
        }
        return s / 2;
    }
}
