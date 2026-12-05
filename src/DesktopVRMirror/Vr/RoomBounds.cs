using System.Numerics;
using System.Runtime.InteropServices;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Valve.VR;
using Vortice.Mathematics;

namespace DesktopVRMirror.Vr;

// room boundary: walls, floor level, drawing
sealed class RoomBounds : IDisposable
{
    const int MaxWalls = 48;
    const float OutlinePxPerM = 256f;
    const float LineW = 0.02f, PxPerM = 128f, NearPiece = 1f, GridStep = 0.3f;
    // pose origin height when lying
    const float ControllerRest = 0.025f;
    const float DotsSize = 1.2f, CanvasSize = 12f, StrokeStep = 0.03f, MinStroke = 0.15f;
    const int DotsPx = 512, CanvasPx = 768, StripW = 32, StripH = 8;
    const uint WallOrder = 1, FloorOrder = 2;

    static readonly byte[] StripPx = Strip();

    readonly D3DDevice _dev;
    readonly List<Overlay> _pool = new();
    readonly List<OverlayTexture> _tex = new();
    Overlay? _outline;
    OverlayTexture? _outlineTex;
    Vector2 _outlineCenter;
    bool _outlineMode;
    float _outlineShown = -1;
    // <0 unknown, 0 hidden
    readonly List<float> _shown = new();
    readonly List<(Vector2 A, Vector2 B)> _walls = new();
    readonly List<List<Vector2>> _strokes = new();
    List<List<Vector2>>? _cleared;
    RoomShape.Result _shape = RoomShape.Result.Empty;
    RoomSettings _s = RoomSettings.Default;
    bool _shapeDirty = true, _wallsDirty = true, _placeDirty = true, _tintDirty = true;
    long _builtAt;
    float? _floor;
    float _placedFloor = float.NaN;
    Matrix4x4 _r2s = Matrix4x4.Identity, _s2r = Matrix4x4.Identity;
    Vector3 _hmdRaw;

    Overlay? _dots;
    bool _dotsShown;
    float _measureMin = float.PositiveInfinity;

    Overlay? _canvas;
    OverlayTexture? _canvasTex;
    byte[]? _canvasPx;
    Vector2 _canvasCenter;
    bool _canvasDirty, _canvasShown;
    long _canvasAt;
    List<Vector2>? _stroke;
    int _strokeHand = -1;

    public RoomTool Tool { get; private set; }
    // floor or strokes changed
    public event Action? Changed;
    public float? Floor => _floor;
    public int StrokeHand => _strokeHand;
    public IReadOnlyList<IReadOnlyList<Vector2>> Strokes => _strokes;

    public RoomBounds(D3DDevice dev, float? floor, IEnumerable<float[]> strokes)
    {
        _dev = dev;
        _floor = floor;
        foreach (var f in strokes)
        {
            var s = new List<Vector2>(f.Length / 2);
            for (int i = 0; i + 1 < f.Length; i += 2) s.Add(new Vector2(f[i], f[i + 1]));
            if (s.Count >= 3) _strokes.Add(s);
        }
    }

    float StandingFloorRaw => Vector3.Transform(Vector3.Zero, _s2r).Y;
    float FloorRaw => _floor ?? StandingFloorRaw;
    float? MeasuredRaw => float.IsInfinity(_measureMin) ? null : _measureMin - ControllerRest;
    Vector3 ToRaw(Vector3 standing) => Vector3.Transform(standing, _s2r);

    public RoomStatus Status => new(Tool,
        _floor is { } f ? f - StandingFloorRaw : null,
        Tool == RoomTool.Floor && MeasuredRaw is { } m ? m - StandingFloorRaw : null,
        _strokes.Count, _shape.Area, _walls.Count)
    { CanUndo = _strokes.Count > 0 || _cleared != null };

    public void Configure(RoomSettings s)
    {
        if (s == _s) return;
        if (s.Height != _s.Height || (s.Visibility == RoomVisibility.Near) != (_s.Visibility == RoomVisibility.Near))
            _wallsDirty = true;
        if (s.Color != _s.Color || s.Opacity != _s.Opacity) _tintDirty = true;
        _s = s;
    }

    public void Update(Devices devices)
    {
        ReadSpace();
        if (devices.TryHmd(out var hmd)) _hmdRaw = ToRaw(hmd.Translation);
        if (_shapeDirty)
        {
            _shapeDirty = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _shape = RoomShape.Build(_strokes, MaxWalls);
            _wallsDirty = true;
            Log.Info($"Room shape: {_strokes.Count} strokes, {_shape.Loops.Count} loops, {_shape.Segments} segments, {_shape.Area:0.00} m2, {sw.ElapsedMilliseconds} ms");
        }
        if (_wallsDirty && Environment.TickCount64 - _builtAt >= 150) BuildWalls();
        var floor = FloorRaw;
        if (_placeDirty || floor != _placedFloor) Place(floor);
        if (_tintDirty) Tint();
        Visibility(devices);
        UpdateDots(devices);
        UpdateCanvas(floor);
    }

    void ReadSpace()
    {
        var m = VrMath.FromHmd(OpenVR.System.GetRawZeroPoseToStandingAbsoluteTrackingPose());
        if (m.M11 == 0 && m.M22 == 0 && m.M33 == 0) m = Matrix4x4.Identity;
        if (m == _r2s) return;
        _r2s = m;
        _s2r = VrMath.Invert(m);
        _placeDirty = _canvasDirty = true;
    }

    // tools

    public void ToggleFloor(bool cancel)
    {
        if (Tool == RoomTool.Floor)
        {
            if (!cancel && MeasuredRaw is { } y)
            {
                _floor = y;
                Log.Info($"Room floor set: {y - StandingFloorRaw:+0.000;-0.000} m from SteamVR floor");
                Changed?.Invoke();
            }
            Tool = RoomTool.None;
            return;
        }
        if (cancel) return;
        EndDraw();
        _measureMin = float.PositiveInfinity;
        Tool = RoomTool.Floor;
    }

    public void ToggleDraw()
    {
        if (Tool == RoomTool.Draw)
        {
            EndDraw();
            return;
        }
        Tool = RoomTool.Draw;
        _canvasCenter = new Vector2(_hmdRaw.X, _hmdRaw.Z);
        _canvasDirty = true;
    }

    void EndDraw()
    {
        if (Tool != RoomTool.Draw) return;
        EndStroke();
        Tool = RoomTool.None;
    }

    public void Undo()
    {
        if (_stroke != null) return;
        if (_strokes.Count > 0) _strokes.RemoveAt(_strokes.Count - 1);
        else if (_cleared != null)
        {
            _strokes.AddRange(_cleared);
            _cleared = null;
        }
        else return;
        _shapeDirty = true;
        Changed?.Invoke();
    }

    public void Clear()
    {
        _stroke = null;
        _strokeHand = -1;
        _canvasDirty = true;
        if (_strokes.Count == 0) return;
        _cleared = _strokes.ToList();
        _strokes.Clear();
        _shapeDirty = true;
        Changed?.Invoke();
    }

    // standing ray to the floor plane
    public Vector3? FloorHit(Vector3 origin, Vector3 dir)
    {
        var o = ToRaw(origin);
        var d = Vector3.TransformNormal(dir, _s2r);
        if (d.Y > -0.02f) return null;
        var t = (FloorRaw - o.Y) / d.Y;
        if (t < 0 || t > 20) return null;
        return Vector3.Transform(o + d * t, _r2s);
    }

    // one stroke at a time
    public void DrawInput(int hand, Vector3? hit, bool down)
    {
        if (Tool != RoomTool.Draw || (_strokeHand >= 0 && _strokeHand != hand)) return;
        if (!down)
        {
            if (_strokeHand == hand) EndStroke();
            return;
        }
        if (hit is not { } p) return;
        var r = ToRaw(p);
        var q = new Vector2(r.X, r.Z);
        if (_stroke == null)
        {
            _stroke = new List<Vector2> { q };
            _strokeHand = hand;
            _canvasDirty = true;
        }
        else if (Vector2.Distance(_stroke[^1], q) >= StrokeStep)
        {
            _stroke.Add(q);
            _canvasDirty = true;
        }
    }

    void EndStroke()
    {
        var s = _stroke;
        _stroke = null;
        _strokeHand = -1;
        _canvasDirty = true;
        if (s == null || s.Count < 3) return;
        float len = 0;
        for (int i = 1; i < s.Count; i++) len += Vector2.Distance(s[i - 1], s[i]);
        if (len < MinStroke) return;
        _strokes.Add(s);
        _cleared = null;
        _shapeDirty = true;
        Changed?.Invoke();
    }

    // walls

    static int Pieces((Vector2 A, Vector2 B) s, float piece) => Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(s.A, s.B) / piece));

    void BuildWalls()
    {
        _wallsDirty = false;
        _builtAt = Environment.TickCount64;
        _walls.Clear();
        var segs = new List<(Vector2 A, Vector2 B)>();
        foreach (var loop in _shape.Loops)
            for (int i = 0; i < loop.Count; i++) segs.Add((loop[i], loop[(i + 1) % loop.Count]));
        if (_s.Visibility == RoomVisibility.Near && segs.Count > 0)
        {
            // short pieces fade locally
            var piece = NearPiece;
            while (segs.Sum(x => Pieces(x, piece)) > MaxWalls) piece *= 1.25f;
            foreach (var x in segs)
            {
                var n = Pieces(x, piece);
                for (int k = 0; k < n; k++) _walls.Add((Vector2.Lerp(x.A, x.B, k / (float)n), Vector2.Lerp(x.A, x.B, (k + 1) / (float)n)));
            }
        }
        else if (!_s.IsLine) _walls.AddRange(segs.Take(MaxWalls));
        // floor line: one texture, no seams
        _outlineMode = _s.IsLine && _s.Visibility != RoomVisibility.Near && segs.Count > 0;
        if (_outlineMode) PaintOutline(segs);
        else SetOutlineAlpha(0);
        while (_pool.Count < _walls.Count)
        {
            var o = new Overlay($"dvrm.room.{_pool.Count}", $"DesktopVRMirror room {_pool.Count}");
            o.SortOrder = WallOrder;
            _pool.Add(o);
            _tex.Add(new OverlayTexture(_dev));
            _shown.Add(-1);
        }
        for (int i = 0; i < _walls.Count; i++) Upload(i, _walls[i]);
        _dev.Context.Flush();
        for (int i = 0; i < _walls.Count; i++)
        {
            Texture(i, _walls[i]);
            _shown[i] = _shown[i] == 0 ? 0 : -1;
        }
        for (int i = _walls.Count; i < _pool.Count; i++) SetAlpha(i, 0);
        _placeDirty = _tintDirty = true;
    }

    // whole floor line in one texture
    void PaintOutline(List<(Vector2 A, Vector2 B)> segs)
    {
        var (px, w, h, center, ppm) = OutlinePixels(segs);
        if (_outline == null)
        {
            _outline = new Overlay("dvrm.room.outline", "DesktopVRMirror room line");
            _outline.SortOrder = WallOrder;
            _outlineTex = new OverlayTexture(_dev);
        }
        _outlineTex!.Ensure(w, h);
        var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
        try { _dev.Context.UpdateSubresource(_outlineTex.Texture!, 0, null, pin.AddrOfPinnedObject(), (uint)(w * 4), 0); }
        finally { pin.Free(); }
        _dev.Context.Flush();
        _outline.SetTexture(_outlineTex.Texture!.NativePointer);
        _outline.WidthMeters = w / ppm;
        _outlineCenter = center;
        _outlineShown = _outlineShown == 0 ? 0 : -1;
    }

    // rows go along +z
    public static (byte[] Px, int W, int H, Vector2 Center, float Ppm) OutlinePixels(IReadOnlyList<(Vector2 A, Vector2 B)> segs)
    {
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var (a, b) in segs)
        {
            minX = MathF.Min(minX, MathF.Min(a.X, b.X));
            minZ = MathF.Min(minZ, MathF.Min(a.Y, b.Y));
            maxX = MathF.Max(maxX, MathF.Max(a.X, b.X));
            maxZ = MathF.Max(maxZ, MathF.Max(a.Y, b.Y));
        }
        const float Margin = 0.05f;
        minX -= Margin;
        minZ -= Margin;
        var ppm = MathF.Min(OutlinePxPerM, 2048 / MathF.Max(maxX + Margin - minX, maxZ + Margin - minZ));
        int w = Math.Max(8, (int)MathF.Ceiling((maxX + Margin - minX) * ppm)), h = Math.Max(8, (int)MathF.Ceiling((maxZ + Margin - minZ) * ppm));
        var px = new byte[w * h * 4];
        var half = LineW / 2 * ppm;
        foreach (var (a, b) in segs)
        {
            var pa = new Vector2((a.X - minX) * ppm, (a.Y - minZ) * ppm);
            var pb = new Vector2((b.X - minX) * ppm, (b.Y - minZ) * ppm);
            int x0 = Math.Max(0, (int)(MathF.Min(pa.X, pb.X) - half - 2)), x1 = Math.Min(w - 1, (int)(MathF.Max(pa.X, pb.X) + half + 2));
            int y0 = Math.Max(0, (int)(MathF.Min(pa.Y, pb.Y) - half - 2)), y1 = Math.Min(h - 1, (int)(MathF.Max(pa.Y, pb.Y) + half + 2));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var d = RoomShape.SegDist(new Vector2(x + 0.5f, y + 0.5f), pa, pb);
                    // strip profile, max not sum
                    var v = (byte)(Math.Clamp((1f - d / (half + 0.5f)) * 1.6f, 0, 1) * 255);
                    var i = (y * w + x) * 4;
                    if (v <= px[i + 3]) continue;
                    px[i] = px[i + 1] = px[i + 2] = 255;
                    px[i + 3] = v;
                }
        }
        return (px, w, h, new Vector2(minX + w / ppm / 2, minZ + h / ppm / 2), ppm);
    }

    void SetOutlineAlpha(float a)
    {
        if (_outline == null) return;
        if (a < 0.01f)
        {
            if (_outlineShown != 0)
            {
                _outline.Visible = false;
                _outlineShown = 0;
            }
            return;
        }
        if (_outlineShown > 0 && MathF.Abs(_outlineShown - a) < 0.01f) return;
        _outline.Alpha = a;
        if (_outlineShown <= 0) _outline.Visible = true;
        _outlineShown = a;
    }

    static float Len((Vector2 A, Vector2 B) w) => MathF.Max(Vector2.Distance(w.A, w.B), 0.01f);

    (int W, int H) GridSize(float len) =>
        (Math.Clamp((int)MathF.Round(len * PxPerM), 8, 2048), Math.Clamp((int)MathF.Round(_s.Height * PxPerM), 8, 512));

    // own texture, raw uploads fail
    void Upload(int i, (Vector2 A, Vector2 B) w)
    {
        var len = Len(w);
        var (tw, th) = _s.IsLine ? (StripW, StripH) : GridSize(len);
        var px = _s.IsLine ? StripPx : Grid(tw, th, len, _s.Height);
        var t = _tex[i];
        t.Ensure(tw, th);
        var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
        try { _dev.Context.UpdateSubresource(t.Texture!, 0, null, pin.AddrOfPinnedObject(), (uint)(tw * 4), 0); }
        finally { pin.Free(); }
    }

    void Texture(int i, (Vector2 A, Vector2 B) w)
    {
        var o = _pool[i];
        o.SetTexture(_tex[i].Texture!.NativePointer);
        var len = Len(w);
        if (_s.IsLine)
        {
            var width = len + LineW;
            o.WidthMeters = width;
            o.TexelAspect = width * StripH / (StripW * LineW);
            return;
        }
        var (tw, th) = GridSize(len);
        o.WidthMeters = len;
        o.TexelAspect = len / tw / (_s.Height / th);
    }

    void Place(float floor)
    {
        _placeDirty = false;
        _placedFloor = floor;
        for (int i = 0; i < _walls.Count; i++) _pool[i].SetWorldTransform(WallPose(_walls[i], floor, i) * _r2s);
        if (_outlineMode) _outline!.SetWorldTransform(Flat(Vector3.UnitX, new Vector3(_outlineCenter.X, floor + 0.003f, _outlineCenter.Y)) * _r2s);
    }

    Matrix4x4 WallPose((Vector2 A, Vector2 B) w, float floor, int i)
    {
        var d = w.B - w.A;
        var x = d.LengthSquared() > 1e-8f ? Vector3.Normalize(new Vector3(d.X, 0, d.Y)) : Vector3.UnitX;
        var mid = (w.A + w.B) / 2;
        // own height per strip, overlaps never coplanar
        if (_s.IsLine) return Flat(x, new Vector3(mid.X, floor + 0.003f + i * 0.0002f, mid.Y));
        var y = Vector3.UnitY;
        return Basis(x, y, Vector3.Cross(x, y), new Vector3(mid.X, floor + _s.Height / 2, mid.Y));
    }

    // lying on the floor, x along
    static Matrix4x4 Flat(Vector3 x, Vector3 t)
    {
        var z = Vector3.UnitY;
        return Basis(x, Vector3.Cross(z, x), z, t);
    }

    static Matrix4x4 Basis(Vector3 x, Vector3 y, Vector3 z, Vector3 t) =>
        new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, t.X, t.Y, t.Z, 1);

    void Tint()
    {
        _tintDirty = false;
        float r = ((_s.Color >> 16) & 0xFF) / 255f, g = ((_s.Color >> 8) & 0xFF) / 255f, b = (_s.Color & 0xFF) / 255f;
        foreach (var o in _pool) o.SetColor(r, g, b);
        _outline?.SetColor(r, g, b);
        if (_outlineShown > 0) _outlineShown = -1;
        _dots?.SetColor(r, g, b);
        _canvas?.SetColor(r, g, b);
        for (int i = 0; i < _shown.Count; i++) if (_shown[i] > 0) _shown[i] = -1;
    }

    void Visibility(Devices devices)
    {
        var tool = Tool != RoomTool.None;
        var opacity = _s.Opacity;
        var near = _s.Visibility == RoomVisibility.Near && !tool;
        var off = _s.Visibility == RoomVisibility.Off && !tool;
        Span<Vector2> probes = stackalloc Vector2[3];
        var np = 0;
        if (near)
        {
            // head and both hands
            Probe(devices, OpenVR.k_unTrackedDeviceIndex_Hmd, probes, ref np);
            Probe(devices, devices.Left, probes, ref np);
            Probe(devices, devices.Right, probes, ref np);
        }
        var dist = _s.NearDistance;
        for (int i = 0; i < _walls.Count; i++)
        {
            var a = off ? 0 : opacity;
            if (near)
            {
                var d = float.MaxValue;
                for (int k = 0; k < np; k++) d = MathF.Min(d, RoomShape.SegDist(probes[k], _walls[i].A, _walls[i].B));
                a = opacity * Math.Clamp((dist - d) / (dist * 0.5f), 0, 1);
            }
            SetAlpha(i, a);
        }
        SetOutlineAlpha(_outlineMode && !off ? opacity : 0);
    }

    void Probe(Devices devices, uint idx, Span<Vector2> probes, ref int n)
    {
        if (!devices.TryPose(idx, out var p)) return;
        var r = ToRaw(p.Translation);
        probes[n++] = new Vector2(r.X, r.Z);
    }

    void SetAlpha(int i, float a)
    {
        var was = _shown[i];
        if (a < 0.01f)
        {
            if (was != 0)
            {
                _pool[i].Visible = false;
                _shown[i] = 0;
            }
            return;
        }
        if (was > 0 && MathF.Abs(was - a) < 0.01f) return;
        _pool[i].Alpha = a;
        if (was <= 0) _pool[i].Visible = true;
        _shown[i] = a;
    }

    // floor tool: dots circle at the lowest point

    void UpdateDots(Devices devices)
    {
        if (Tool != RoomTool.Floor || !devices.TryHmd(out _))
        {
            if (_dotsShown)
            {
                _dots!.Visible = false;
                _dotsShown = false;
            }
            return;
        }
        if (devices.TryPose(devices.Left, out var l)) _measureMin = MathF.Min(_measureMin, ToRaw(l.Translation).Y);
        if (devices.TryPose(devices.Right, out var r)) _measureMin = MathF.Min(_measureMin, ToRaw(r.Translation).Y);
        if (_dots == null)
        {
            _dots = new Overlay("dvrm.room.dots", "DesktopVRMirror floor");
            _dots.SortOrder = FloorOrder;
            _dots.SetRaw(DotsTexture(), DotsPx, DotsPx);
            _dots.WidthMeters = DotsSize;
            _dots.Alpha = 0.9f;
            _tintDirty = true;
        }
        var y = MeasuredRaw ?? FloorRaw;
        _dots.SetWorldTransform(Flat(Vector3.UnitX, new Vector3(_hmdRaw.X, y + 0.002f, _hmdRaw.Z)) * _r2s);
        if (!_dotsShown)
        {
            _dots.Visible = true;
            _dotsShown = true;
        }
    }

    static byte[] DotsTexture()
    {
        var px = new byte[DotsPx * DotsPx * 4];
        var scale = DotsPx / DotsSize;
        var c = DotsPx / 2f;
        const float Dot = 0.008f, Rim = DotsSize / 2 - 0.02f;
        for (int y = 0; y < DotsPx; y++)
            for (int x = 0; x < DotsPx; x++)
            {
                var mx = (x + 0.5f - c) / scale;
                var my = (y + 0.5f - c) / scale;
                var r = MathF.Sqrt(mx * mx + my * my);
                // 10 cm grid inside the rim
                var gx = mx - MathF.Round(mx / 0.1f) * 0.1f;
                var gy = my - MathF.Round(my / 0.1f) * 0.1f;
                var dot = r < Rim - 0.03f ? Math.Clamp((Dot - MathF.Sqrt(gx * gx + gy * gy)) * scale + 0.5f, 0, 1) : 0;
                var rim = Math.Clamp(1.2f - MathF.Abs(r - Rim) * scale, 0, 1) * 0.6f;
                var i = (y * DotsPx + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = 255;
                px[i + 3] = (byte)(MathF.Max(dot, rim) * 255);
            }
        return px;
    }

    // draw tool: current stroke on a floor canvas

    void UpdateCanvas(float floor)
    {
        if (Tool != RoomTool.Draw)
        {
            if (_canvasShown)
            {
                _canvas!.Visible = false;
                _canvasShown = false;
            }
            return;
        }
        if (_canvas == null)
        {
            _canvas = new Overlay("dvrm.room.canvas", "DesktopVRMirror room drawing");
            _canvas.SortOrder = FloorOrder;
            _canvas.WidthMeters = CanvasSize;
            _canvasTex = new OverlayTexture(_dev);
            _canvasTex.Ensure(CanvasPx, CanvasPx);
            _canvasPx = new byte[CanvasPx * CanvasPx * 4];
            _tintDirty = true;
            _canvasDirty = true;
        }
        var now = Environment.TickCount64;
        if (_canvasDirty && now - _canvasAt >= 50)
        {
            _canvasDirty = false;
            _canvasAt = now;
            Paint();
            var pin = GCHandle.Alloc(_canvasPx, GCHandleType.Pinned);
            try
            {
                _dev.Context.UpdateSubresource(_canvasTex!.Texture!, 0, new Box(0, 0, 0, CanvasPx, CanvasPx, 1), pin.AddrOfPinnedObject(), CanvasPx * 4, 0);
                _dev.Context.Flush();
            }
            finally { pin.Free(); }
            _canvas.SetTexture(_canvasTex.Texture!.NativePointer);
            _canvas.SetWorldTransform(Flat(Vector3.UnitX, new Vector3(_canvasCenter.X, floor + 0.004f, _canvasCenter.Y)) * _r2s);
        }
        if (!_canvasShown)
        {
            _canvas.Visible = true;
            _canvasShown = true;
        }
    }

    void Paint()
    {
        Array.Clear(_canvasPx!);
        if (_stroke is not { Count: > 0 } s) return;
        for (int i = 1; i < s.Count; i++) Seg(s[i - 1], s[i], 1f, false);
        // closing line, dashed
        if (s.Count > 2) Seg(s[^1], s[0], 0.55f, true);
        Seg(s[0], s[0], 1f, false, 3f);
    }

    Vector2 ToPx(Vector2 p) => new(
        (p.X - _canvasCenter.X + CanvasSize / 2) / CanvasSize * CanvasPx,
        (p.Y - _canvasCenter.Y + CanvasSize / 2) / CanvasSize * CanvasPx);

    void Seg(Vector2 a, Vector2 b, float alpha, bool dashed, float radius = 1.6f)
    {
        var pa = ToPx(a);
        var pb = ToPx(b);
        int x0 = Math.Max(0, (int)(MathF.Min(pa.X, pb.X) - radius - 1)), x1 = Math.Min(CanvasPx - 1, (int)(MathF.Max(pa.X, pb.X) + radius + 1));
        int y0 = Math.Max(0, (int)(MathF.Min(pa.Y, pb.Y) - radius - 1)), y1 = Math.Min(CanvasPx - 1, (int)(MathF.Max(pa.Y, pb.Y) + radius + 1));
        var ab = pb - pa;
        var l2 = ab.LengthSquared();
        var len = MathF.Sqrt(l2);
        var dash = 0.2f / CanvasSize * CanvasPx;
        var px = _canvasPx!;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                var t = l2 < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - pa, ab) / l2, 0, 1);
                var cov = Math.Clamp(radius + 0.5f - Vector2.Distance(p, pa + ab * t), 0, 1);
                if (cov <= 0 || (dashed && t * len % dash > dash * 0.6f)) continue;
                var i = (y * CanvasPx + x) * 4;
                var v = (byte)(cov * alpha * 255);
                if (v <= px[i + 3]) continue;
                px[i] = px[i + 1] = px[i + 2] = 255;
                px[i + 3] = v;
            }
    }

    // textures, white with alpha

    static byte[] Strip()
    {
        var px = new byte[StripW * StripH * 4];
        for (int y = 0; y < StripH; y++)
        {
            var a = Math.Clamp((1f - MathF.Abs((y + 0.5f) / StripH * 2f - 1f)) * 1.6f, 0, 1);
            for (int x = 0; x < StripW; x++)
            {
                var i = (y * StripW + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = 255;
                px[i + 3] = (byte)(a * 255);
            }
        }
        return px;
    }

    // rows follow the height
    static byte[] Grid(int tw, int th, float len, float h)
    {
        var rows = Math.Max(1, (int)MathF.Round(h / GridStep));
        var cols = Math.Max(1, (int)MathF.Round(len / (h / rows)));
        var ra = Lines(th, rows, true);
        // end edge belongs to the next wall
        var ca = Lines(tw, cols, false);
        var px = new byte[tw * th * 4];
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                var i = (y * tw + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = 255;
                px[i + 3] = (byte)(MathF.Max(ra[y], ca[x]) * 255);
            }
        return px;
    }

    // n+1 even lines, edges inset
    static float[] Lines(int size, int n, bool last)
    {
        const float T = 2.2f;
        var a = new float[size];
        for (int k = 0; k <= (last ? n : n - 1); k++)
        {
            var c = Math.Clamp(k * size / (float)n, T / 2, size - T / 2);
            for (int i = Math.Max(0, (int)(c - T) - 1); i < Math.Min(size, (int)(c + T) + 2); i++)
                a[i] = MathF.Max(a[i], Math.Clamp(T / 2 + 0.5f - MathF.Abs(i + 0.5f - c), 0, 1));
        }
        return a;
    }

    public void Dispose()
    {
        foreach (var o in _pool) o.Dispose();
        _pool.Clear();
        foreach (var t in _tex) t.Dispose();
        _tex.Clear();
        _outline?.Dispose();
        _outlineTex?.Dispose();
        _dots?.Dispose();
        _canvas?.Dispose();
        _canvasTex?.Dispose();
    }
}
