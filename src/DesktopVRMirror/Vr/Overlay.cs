using System.Numerics;
using Valve.VR;

namespace DesktopVRMirror.Vr;

sealed class Overlay : IDisposable
{
    readonly ulong _handle;
    public string Key { get; }
    public ulong Handle => _handle;

    public Overlay(string key, string name)
    {
        Key = key;
        Check(OpenVR.Overlay.CreateOverlay(key, name, ref _handle), "CreateOverlay");
    }

    public static void Check(EVROverlayError err, string what)
    {
        if (err != EVROverlayError.None) throw new InvalidOperationException($"{what}: {err}");
    }

    static void Try(EVROverlayError err, string what)
    {
        if (err != EVROverlayError.None) Log.Warn($"{what}: {err}");
    }

    public void SetTexture(IntPtr d3dTexture)
    {
        var t = new Texture_t { handle = d3dTexture, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
        Try(OpenVR.Overlay.SetOverlayTexture(_handle, ref t), "SetOverlayTexture");
    }

    // static RGBA pixels
    public void SetRaw(byte[] rgba, uint w, uint h)
    {
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(rgba, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { Try(OpenVR.Overlay.SetOverlayRaw(_handle, pin.AddrOfPinnedObject(), w, h, 4), "SetOverlayRaw"); }
        finally { pin.Free(); }
    }

    public float TexelAspect { set => Try(OpenVR.Overlay.SetOverlayTexelAspect(_handle, value), "SetOverlayTexelAspect"); }

    public float WidthMeters { set => Try(OpenVR.Overlay.SetOverlayWidthInMeters(_handle, value), "SetOverlayWidthInMeters"); }
    public float Alpha { set => Try(OpenVR.Overlay.SetOverlayAlpha(_handle, value), "SetOverlayAlpha"); }
    // gray tint, 1 = normal
    public float Brightness { set => Try(OpenVR.Overlay.SetOverlayColor(_handle, value, value, value), "SetOverlayColor"); }
    // tint, multiplies texture
    public void SetColor(float r, float g, float b) => Try(OpenVR.Overlay.SetOverlayColor(_handle, r, g, b), "SetOverlayColor");
    public float Curvature { set => Try(OpenVR.Overlay.SetOverlayCurvature(_handle, value), "SetOverlayCurvature"); }
    public uint SortOrder { set => Try(OpenVR.Overlay.SetOverlaySortOrder(_handle, value), "SetOverlaySortOrder"); }

    public void SetCrop(float u0, float v0, float u1, float v1)
    {
        var b = new VRTextureBounds_t { uMin = u0, vMin = v0, uMax = u1, vMax = v1 };
        Try(OpenVR.Overlay.SetOverlayTextureBounds(_handle, ref b), "SetOverlayTextureBounds");
    }

    public void SetWorldTransform(Matrix4x4 m)
    {
        var h = VrMath.ToHmd(m);
        Try(OpenVR.Overlay.SetOverlayTransformAbsolute(_handle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref h), "SetOverlayTransformAbsolute");
    }

    public void SetDeviceTransform(uint device, Matrix4x4 m)
    {
        var h = VrMath.ToHmd(m);
        Try(OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(_handle, device, ref h), "SetOverlayTransformTrackedDeviceRelative");
    }

    public bool Visible
    {
        get => OpenVR.Overlay.IsOverlayVisible(_handle);
        set => Try(value ? OpenVR.Overlay.ShowOverlay(_handle) : OpenVR.Overlay.HideOverlay(_handle), "Show/HideOverlay");
    }

    public void Dispose()
    {
        if (OpenVR.Overlay != null) OpenVR.Overlay.DestroyOverlay(_handle);
    }
}
