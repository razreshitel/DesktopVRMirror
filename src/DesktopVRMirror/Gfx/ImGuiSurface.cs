using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace DesktopVRMirror.Gfx;

abstract record UiInput
{
    public abstract void Apply(ImGuiIOPtr io);
}

sealed record UiMouseMove(float X, float Y) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddMousePosEvent(X, Y);
}

sealed record UiMouseLeave : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
}

sealed record UiMouseButton(int Button, bool Down) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddMouseButtonEvent(Button, Down);
}

sealed record UiWheel(float Dx, float Dy) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddMouseWheelEvent(Dx, Dy);
}

sealed record UiChar(uint C) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddInputCharacter(C);
}

sealed record UiKey(ImGuiKey Key, bool Down) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddKeyEvent(Key, Down);
}

sealed record UiFocus(bool Focused) : UiInput
{
    public override void Apply(ImGuiIOPtr io) => io.AddFocusEvent(Focused);
}

// one ImGui context + renderer
sealed class ImGuiSurface : IDisposable
{
    readonly ImGuiContextPtr _ctx;
    readonly ImGuiRenderer _renderer;
    readonly IUiFrontend _ui;
    readonly ConcurrentQueue<UiInput> _input = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _last;

    public UiSurfaceKind Kind { get; }
    public bool WantTextInput { get; private set; }
    public bool WantMouse { get; private set; }

    public ImGuiSurface(D3DDevice dev, IUiFrontend ui, UiSurfaceKind kind)
    {
        Kind = kind;
        _ui = ui;
        _ctx = ImGui.CreateContext();
        ImGui.SetCurrentContext(_ctx);
        var io = ImGui.GetIO();
        unsafe { io.IniFilename = null; }
        ImGuiRenderer.ConfigureIo(io);
        _renderer = new ImGuiRenderer(dev.Device, dev.Context);
        _ui.Setup(kind);
    }

    public void Post(UiInput e) => _input.Enqueue(e);

    public void Render(IBackend backend, ID3D11RenderTargetView rtv, int width, int height)
    {
        ImGui.SetCurrentContext(_ctx);
        var io = ImGui.GetIO();
        var now = _clock.Elapsed.TotalSeconds;
        io.DeltaTime = (float)Math.Clamp(now - _last, 1e-4, 0.25);
        _last = now;
        io.DisplaySize = new Vector2(width, height);
        while (_input.TryDequeue(out var e)) e.Apply(io);

        ImGui.NewFrame();
        ImGuiRenderer.Current = _renderer;
        try
        {
            _ui.Draw(new UiFrame(backend, Kind, width, height, io.DeltaTime, now));
        }
        catch (Exception ex)
        {
            Log.Error("UI draw", ex);
        }
        finally { ImGuiRenderer.Current = null; }
        ImGui.Render();
        _renderer.Render(ImGui.GetDrawData(), rtv, width, height, new Color4(0, 0, 0, 0));
        WantTextInput = io.WantTextInput;
        WantMouse = io.WantCaptureMouse;
    }

    public void Dispose()
    {
        ImGui.SetCurrentContext(_ctx);
        _renderer.Dispose();
        ImGui.DestroyContext(_ctx);
    }
}
