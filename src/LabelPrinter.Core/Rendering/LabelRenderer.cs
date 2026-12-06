using LabelPrinter.Model;
using LabelPrinter.Printing;
using QRCoder;
using SkiaSharp;

namespace LabelPrinter.Rendering;

/// <summary>
/// Renders a <see cref="LabelDocument"/> at printer resolution (300 dpi) and reduces it to
/// black and white. The preview in the browser is exactly this bitmap.
/// </summary>
public sealed class LabelRenderer(FontCatalog fonts, IconCatalog icons)
{
    private const double PointsToDots = LabelMedia.Dpi / 72.0;
    private static readonly double Dpm = LabelMedia.DotsPerMm;

    /// <summary>Black-and-white bitmap in design orientation.</summary>
    public MonoBitmap Render(LabelDocument doc)
    {
        var (width, height) = doc.DesignDots;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            foreach (var element in doc.Elements)
            {
                DrawElement(canvas, doc, element);
            }
        }

        var mono = new MonoBitmap(width, height);
        var threshold = (byte)Math.Clamp(doc.Threshold, 1, 254);
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                mono[x, y] = pixels[row + x] < threshold;
            }
        }

        return mono;
    }

    /// <summary>Bitmap in print orientation (width across the tape) for the raster encoder.</summary>
    public MonoBitmap RenderForPrint(LabelDocument doc)
    {
        var design = Render(doc);
        return doc.Orientation == LabelOrientation.Landscape ? design.RotateClockwise() : design;
    }

    public static byte[] ToPng(MonoBitmap mono, int scale = 1)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(mono.Width, mono.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        for (var y = 0; y < mono.Height; y++)
        {
            for (var x = 0; x < mono.Width; x++)
            {
                pixels[y * stride + x] = mono[x, y] ? (byte)0 : (byte)255;
            }
        }

        if (scale > 1)
        {
            var info = new SKImageInfo(Math.Max(1, mono.Width / scale), Math.Max(1, mono.Height / scale), SKColorType.Gray8, SKAlphaType.Opaque);
            using var small = bitmap.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
            return small.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        }

        return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    public string RenderDataUrl(LabelDocument doc, int scale = 1)
        => "data:image/png;base64," + Convert.ToBase64String(ToPng(Render(doc), scale));

    private void DrawElement(SKCanvas canvas, LabelDocument doc, LabelElement el)
    {
        var w = (float)(el.W * Dpm);
        var h = (float)(el.H * Dpm);
        if (w < 1 || h < 1)
        {
            return;
        }

        var rotation = ((el.Rotation % 360) + 360) % 360 / 90 * 90;
        var swap = rotation is 90 or 270;
        var cw = swap ? h : w;
        var ch = swap ? w : h;

        canvas.Save();
        canvas.Translate((float)(el.X * Dpm) + w / 2, (float)(el.Y * Dpm) + h / 2);
        canvas.RotateDegrees(rotation);
        canvas.Translate(-cw / 2, -ch / 2);

        var invert = el.Invert && el.Kind is ElementKind.Text or ElementKind.Icon or ElementKind.Qr;
        if (invert)
        {
            using var bg = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            var r = (float)(el.Radius * Dpm);
            canvas.DrawRoundRect(new SKRect(0, 0, cw, ch), r, r, bg);
        }

        var ink = invert ? SKColors.White : SKColors.Black;
        switch (el.Kind)
        {
            case ElementKind.Text:
                DrawText(canvas, doc.Resolve(el.Text), el, cw, ch, ink);
                break;
            case ElementKind.Icon:
                DrawIcon(canvas, el, cw, ch, invert);
                break;
            case ElementKind.Qr:
                DrawQr(canvas, doc.Resolve(el.Text), cw, ch, ink);
                break;
            case ElementKind.Frame:
                DrawFrame(canvas, el, cw, ch);
                break;
            case ElementKind.Line:
                DrawLine(canvas, el, cw, ch);
                break;
            case ElementKind.Image:
                DrawImage(canvas, el, cw, ch);
                break;
        }

        canvas.Restore();
    }

    // ---------- Text ----------

    private void DrawText(SKCanvas canvas, string text, LabelElement el, float w, float h, SKColor color)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var padding = el.Invert ? (float)Math.Min(1.2 * Dpm, Math.Min(w, h) * 0.12) : 0f;
        var boxW = w - 2 * padding;
        var boxH = h - 2 * padding;
        if (boxW <= 2 || boxH <= 2)
        {
            return;
        }

        var typeface = fonts.Get(el.Font, el.Bold);
        using var font = new SKFont(typeface) { Edging = SKFontEdging.Antialias, Subpixel = true };

        var maxSize = (float)(el.FontSize * PointsToDots);
        var size = maxSize;
        var lines = Layout(text, font, size, boxW, el.Wrap);
        if (el.AutoFit && !Fits(lines, font, size, boxW, boxH, el.LineSpacing))
        {
            var low = 3 * (float)PointsToDots;
            var high = maxSize;
            for (var i = 0; i < 14; i++)
            {
                var mid = (low + high) / 2;
                var candidate = Layout(text, font, mid, boxW, el.Wrap);
                if (Fits(candidate, font, mid, boxW, boxH, el.LineSpacing))
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            size = low;
            lines = Layout(text, font, size, boxW, el.Wrap);
        }

        font.Size = size;
        var metrics = font.Metrics;
        var capHeight = metrics.CapHeight > 0 ? metrics.CapHeight : size * 0.7f;
        var lineHeight = size * (float)el.LineSpacing;
        var blockHeight = lineHeight * lines.Count;
        var top = el.VAlign switch
        {
            VAlign.Top => padding,
            VAlign.Bottom => padding + boxH - blockHeight,
            _ => padding + (boxH - blockHeight) / 2,
        };

        using var paint = new SKPaint { Color = color, IsAntialias = true };
        for (var i = 0; i < lines.Count; i++)
        {
            var baseline = top + i * lineHeight + (lineHeight + capHeight) / 2;
            var lineWidth = font.MeasureText(lines[i]);
            var x = el.Align switch
            {
                HAlign.Center => padding + (boxW - lineWidth) / 2,
                HAlign.Right => padding + boxW - lineWidth,
                _ => padding,
            };
            canvas.DrawText(lines[i], x, baseline, SKTextAlign.Left, font, paint);
        }
    }

    private static bool Fits(List<string> lines, SKFont font, float size, float w, float h, double spacing)
    {
        font.Size = size;
        var height = size * (float)spacing * lines.Count;
        return height <= h + 0.5f && lines.All(l => Measure(font, l) <= w);
    }

    /// <summary>Line width including glyph overhang beyond the advance (e.g. a trailing "W").</summary>
    private static float Measure(SKFont font, string line)
    {
        var advance = font.MeasureText(line, out var bounds);
        return Math.Max(advance, bounds.Right) - Math.Min(0, bounds.Left);
    }

    internal static List<string> Layout(string text, SKFont font, float size, float maxWidth, bool wrap)
    {
        font.Size = size;
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r", string.Empty).Split('\n'))
        {
            if (!wrap)
            {
                result.Add(paragraph);
                continue;
            }

            var line = string.Empty;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (Measure(font, candidate) <= maxWidth || line.Length == 0)
                {
                    line = candidate;
                    continue;
                }

                result.Add(line);
                line = word;
            }

            result.Add(line);
        }

        return result;
    }

    // ---------- Icon ----------

    private void DrawIcon(SKCanvas canvas, LabelElement el, float w, float h, bool invert)
    {
        var picture = icons.GetPicture(el.Icon, el.StrokeWidth);
        if (picture is null)
        {
            return;
        }

        var padding = invert ? Math.Min(w, h) * 0.14f : 0f;
        var size = Math.Min(w, h) - 2 * padding;
        var scale = size / 24f;
        canvas.Save();
        canvas.Translate((w - size) / 2, (h - size) / 2);
        canvas.Scale(scale);
        if (invert)
        {
            // Draw the black icon through an inverting color filter to get white strokes.
            using var paint = new SKPaint
            {
                ColorFilter = SKColorFilter.CreateColorMatrix(
                [
                    -1, 0, 0, 0, 1,
                    0, -1, 0, 0, 1,
                    0, 0, -1, 0, 1,
                    0, 0, 0, 1, 0,
                ]),
            };
            canvas.DrawPicture(picture, paint);
        }
        else
        {
            canvas.DrawPicture(picture);
        }

        canvas.Restore();
    }

    // ---------- QR ----------

    private static void DrawQr(SKCanvas canvas, string content, float w, float h, SKColor color)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M, forceUtf8: true);
        var matrix = data.ModuleMatrix;
        const int quiet = 2; // QRCoder adds 4 modules; keep 2 to save space on small labels
        var trimmed = 4 - quiet;
        var count = matrix.Count - 2 * trimmed;
        var module = (float)Math.Floor(Math.Min(w, h) / count);
        if (module < 1)
        {
            return;
        }

        var size = module * count;
        var ox = (float)Math.Floor((w - size) / 2);
        var oy = (float)Math.Floor((h - size) / 2);
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        for (var y = 0; y < count; y++)
        {
            for (var x = 0; x < count; x++)
            {
                if (matrix[y + trimmed][x + trimmed])
                {
                    canvas.DrawRect(ox + x * module, oy + y * module, module, module, paint);
                }
            }
        }
    }

    // ---------- Shapes ----------

    private static void DrawFrame(SKCanvas canvas, LabelElement el, float w, float h)
    {
        var thickness = (float)Math.Max(1, el.Thickness * Dpm);
        var radius = (float)(el.Radius * Dpm);
        using var paint = new SKPaint
        {
            Color = SKColors.Black,
            IsAntialias = true,
            Style = el.Filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
            StrokeWidth = thickness,
        };
        var inset = el.Filled ? 0 : thickness / 2;
        canvas.DrawRoundRect(new SKRect(inset, inset, w - inset, h - inset), radius, radius, paint);
    }

    private static void DrawLine(SKCanvas canvas, LabelElement el, float w, float h)
    {
        var thickness = (float)Math.Max(1, el.Thickness * Dpm);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        if (w >= h)
        {
            canvas.DrawRect(0, (h - thickness) / 2, w, thickness, paint);
        }
        else
        {
            canvas.DrawRect((w - thickness) / 2, 0, thickness, h, paint);
        }
    }

    // ---------- Image ----------

    private static void DrawImage(SKCanvas canvas, LabelElement el, float w, float h)
    {
        if (string.IsNullOrEmpty(el.ImageData))
        {
            return;
        }

        using var source = SKBitmap.Decode(Convert.FromBase64String(el.ImageData));
        if (source is null)
        {
            return;
        }

        var scale = Math.Min(w / source.Width, h / source.Height);
        var tw = Math.Max(1, (int)(source.Width * scale));
        var th = Math.Max(1, (int)(source.Height * scale));

        // Flatten transparency onto white, scale, convert to gray.
        using var gray = new SKBitmap(new SKImageInfo(tw, th, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var c = new SKCanvas(gray))
        {
            c.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(source);
            c.DrawImage(image, new SKRect(0, 0, tw, th), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        var pixels = gray.GetPixelSpan();
        var stride = gray.RowBytes;
        if (el.Dither)
        {
            FloydSteinberg(pixels, tw, th, stride);
        }

        using var paint = new SKPaint { IsAntialias = false };
        using var result = SKImage.FromBitmap(gray);
        canvas.DrawImage(result, (float)Math.Floor((w - tw) / 2), (float)Math.Floor((h - th) / 2), new SKSamplingOptions(SKFilterMode.Nearest), paint);
    }

    internal static void FloydSteinberg(Span<byte> pixels, int width, int height, int stride)
    {
        var error = new float[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                var value = pixels[y * stride + x] + error[i];
                var output = value < 128 ? 0 : 255;
                pixels[y * stride + x] = (byte)output;
                var e = value - output;
                if (x + 1 < width)
                {
                    error[i + 1] += e * 7 / 16;
                }

                if (y + 1 < height)
                {
                    if (x > 0)
                    {
                        error[i + width - 1] += e * 3 / 16;
                    }

                    error[i + width] += e * 5 / 16;
                    if (x + 1 < width)
                    {
                        error[i + width + 1] += e * 1 / 16;
                    }
                }
            }
        }
    }
}
