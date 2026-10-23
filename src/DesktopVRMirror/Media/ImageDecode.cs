using System.Drawing;
using System.Drawing.Imaging;
using DesktopVRMirror.Contracts;

namespace DesktopVRMirror.Media;

static class ImageDecode
{
    // PNG/JPEG/etc to RGBA, longest side up to maxSide
    public static ImageData? Decode(Stream stream, int maxSide)
    {
        try
        {
            using var src = new Bitmap(stream);
            var k = Math.Min(1f, maxSide / (float)Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
            using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, w, h);
            }
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[w * h * 4];
            try
            {
                for (int y = 0; y < h; y++)
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w * 4, w * 4);
            }
            finally { bmp.UnlockBits(data); }
            // BGRA to RGBA
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
            return new ImageData(ImageData.NextKey(), w, h, px);
        }
        catch (Exception ex)
        {
            Log.Warn($"Image decode: {ex.Message}");
            return null;
        }
    }

    public static ImageData? Decode(byte[] bytes, int maxSide)
    {
        using var ms = new MemoryStream(bytes);
        return Decode(ms, maxSide);
    }
}
