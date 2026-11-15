using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Gfx;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopVRMirror.Tray;

// UI without VR, fake data
static class UiPreview
{
    public static int Window()
    {
        var backend = new FakeBackend();
        using var dev = new D3DDevice(-1);
        var form = new SettingsWindow();
        var stop = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            using var surface = new ImGuiSurface(dev, new Ui.SettingsUi(), UiSurfaceKind.Desktop);
            form.Input = surface.Post;
            using var target = new SwapChainTarget(dev, form.Hwnd, form.ClientW, form.ClientH);
            while (!stop.IsSet)
            {
                var rtv = target.Begin(form.ClientW, form.ClientH);
                surface.Render(backend, rtv, target.Width, target.Height);
                target.Present();
                stop.Wait(16);
            }
        }) { IsBackground = true, Name = "UiPreview" };
        form.FormClosing += (_, e) =>
        {
            e.Cancel = false;
            stop.Set();
        };
        thread.Start();
        Application.Run(form);
        thread.Join(2000);
        return 0;
    }

    // offscreen render to png
    public static int Shot(string path, UiSurfaceKind kind, int width, int height, int frames)
    {
        var backend = new FakeBackend();
        using var dev = new D3DDevice(-1);
        using var surface = new ImGuiSurface(dev, kind switch
        {
            UiSurfaceKind.Watch => new Watch.WatchUi(),
            UiSurfaceKind.Keyboard => new Keyboard.KeyboardUi(),
            UiSurfaceKind.Toast => new Ui.ToastUi(),
            _ => new Ui.SettingsUi(),
        }, kind);
        var desc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BindFlags = BindFlags.RenderTarget,
        };
        using var tex = dev.Device.CreateTexture2D(desc);
        using var rtv = dev.Device.CreateRenderTargetView(tex);
        surface.Post(new UiMouseMove(width / 2f, height / 2f));
        for (int i = 0; i < frames; i++) surface.Render(backend, rtv, width, height);
        // tests: DVRM_UI_INPUT="m x y;d;u;f n;s file.png"
        foreach (var step in (Environment.GetEnvironmentVariable("DVRM_UI_INPUT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var a = step.Split(' ', 2);
            var n = 1;
            if (a[0] == "m")
            {
                var xy = a[1].Split(' ');
                surface.Post(new UiMouseMove(float.Parse(xy[0]), float.Parse(xy[1])));
            }
            else if (a[0] is "d" or "u") surface.Post(new UiMouseButton(0, a[0] == "d"));
            else if (a[0] == "f") n = int.Parse(a[1]);
            else if (a[0] == "s")
            {
                Save(dev, tex, desc, a[1]);
                continue;
            }
            for (int i = 0; i < n; i++) surface.Render(backend, rtv, width, height);
        }
        for (int i = 0; i < 2; i++) surface.Render(backend, rtv, width, height);
        Save(dev, tex, desc, path);
        return 0;
    }

    static void Save(D3DDevice dev, ID3D11Texture2D tex, Texture2DDescription desc, string path)
    {
        var (width, height) = ((int)desc.Width, (int)desc.Height);
        desc.BindFlags = BindFlags.None;
        desc.Usage = ResourceUsage.Staging;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = dev.Device.CreateTexture2D(desc);
        dev.Context.CopyResource(staging, tex);
        var map = dev.Context.Map(staging, 0, MapMode.Read);
        try
        {
            using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var row = new byte[width * 4];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(map.DataPointer + (nint)(y * map.RowPitch), row, 0, row.Length);
                Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
            }
            bmp.UnlockBits(bd);
            bmp.Save(path, ImageFormat.Png);
        }
        finally { dev.Context.Unmap(staging, 0); }
    }
}
