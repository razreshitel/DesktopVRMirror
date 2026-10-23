using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Gfx;

// ImageData to ImGui texture, valid inside UI draw
public static class UiImages
{
    public static ImTextureRef? Ref(ImageData? img) => img == null ? null : ImGuiRenderer.Current?.ImageRef(img);
}
