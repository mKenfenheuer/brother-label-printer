using SkiaSharp;

namespace LabelPrinter.Rendering;

public static class ImageTools
{
    /// <summary>Decodes an uploaded image, limits it to 1200 px and returns it as base64 PNG.</summary>
    public static string? Normalize(byte[] data, int maxSize = 1200)
    {
        using var source = SKBitmap.Decode(data);
        if (source is null)
        {
            return null;
        }

        var scale = Math.Min(1.0, (double)maxSize / Math.Max(source.Width, source.Height));
        var info = new SKImageInfo(
            Math.Max(1, (int)(source.Width * scale)),
            Math.Max(1, (int)(source.Height * scale)),
            SKColorType.Rgba8888,
            SKAlphaType.Unpremul);
        using var resized = scale < 1 ? source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell)) : source.Copy();
        using var encoded = resized.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(encoded.ToArray());
    }
}
