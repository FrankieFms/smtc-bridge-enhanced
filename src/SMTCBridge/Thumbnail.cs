using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SmtcBridge;

/// <summary>Turns a player's cover bytes into the data URL sent to widgets.</summary>
static class Thumbnail
{
    /// <summary>Longest side kept. Widgets show covers far smaller; this still looks sharp on hi-DPI screens.</summary>
    const int MaxSide = 600;
    /// <summary>Images already this small are sent as they are.</summary>
    const int KeepBytes = 400_000;

    /// <summary>
    /// SMTC Bridge sent the player's bytes as they came, labelled image/jpeg. Some players hand over multi-megabyte PNGs,
    /// which then go out base64-encoded on every request. Large images are scaled down here, and the label matches the
    /// actual format.
    /// </summary>
    public static string ToDataUrl(byte[] bytes, string? contentType)
    {
        var (data, type) = Shrink(bytes) ?? (bytes, Sniff(bytes) ?? (string.IsNullOrEmpty(contentType) ? "image/jpeg" : contentType));
        return $"data:{type};base64,{Convert.ToBase64String(data)}";
    }

    static (byte[] Bytes, string Type)? Shrink(byte[] bytes)
    {
        try
        {
            using var input = new MemoryStream(bytes);
            using var image = Image.FromStream(input, useEmbeddedColorManagement: true, validateImageData: true);
            var side = Math.Max(image.Width, image.Height);
            if (side <= MaxSide && bytes.Length <= KeepBytes) return null;
            var scale = Math.Min(1.0, (double)MaxSide / side);
            var w = Math.Max(1, (int)Math.Round(image.Width * scale));
            var h = Math.Max(1, (int)Math.Round(image.Height * scale));
            var alpha = Image.IsAlphaPixelFormat(image.PixelFormat);
            using var bitmap = new Bitmap(w, h, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                using var wrap = new ImageAttributes();
                wrap.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the edges
                g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrap);
            }
            using var output = new MemoryStream();
            if (alpha)
            {
                bitmap.Save(output, ImageFormat.Png);
                return (output.ToArray(), "image/png");
            }
            var jpeg = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
            using var quality = new EncoderParameters(1);
            quality.Param[0] = new EncoderParameter(Encoder.Quality, 90L);
            bitmap.Save(output, jpeg, quality);
            return (output.ToArray(), "image/jpeg");
        }
        catch (Exception ex)
        {
            Log.Write($"Cover resize skipped: {ex.Message}");
            return null;
        }
    }

    static string? Sniff(byte[] b) =>
        b.Length < 12 ? null :
        b[0] == 0xFF && b[1] == 0xD8 ? "image/jpeg" :
        b[0] == 0x89 && b[1] == 0x50 ? "image/png" :
        b[0] == 0x47 && b[1] == 0x49 ? "image/gif" :
        b[0] == 0x42 && b[1] == 0x4D ? "image/bmp" :
        b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50 ? "image/webp" : null;
}
