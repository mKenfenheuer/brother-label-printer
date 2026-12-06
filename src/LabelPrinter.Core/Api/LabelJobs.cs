using LabelPrinter.Model;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;
using SkiaSharp;

namespace LabelPrinter.Api;

/// <summary>Turns a <see cref="PrintRequest"/> into a print-ready bitmap.</summary>
public sealed class LabelJobs(LabelRenderer renderer, IconCatalog icons)
{
    /// <summary>Builds the bitmap. <paramref name="loadedMedia"/> is used when a quick label names no roll.</summary>
    public (MonoBitmap Image, LabelMedia Media) Build(PrintRequest request, LabelMedia? loadedMedia)
    {
        var sources = (request.Image is null ? 0 : 1) + (request.Document is null ? 0 : 1) + (request.Label is null ? 0 : 1);
        if (sources != 1)
        {
            throw new ArgumentException("Send exactly one of 'image', 'document' or 'label'.");
        }

        if (request.Image is not null)
        {
            var media = request.Media is null ? null : LabelMedia.All.FirstOrDefault(m => m.Id == request.Media);
            if (media is null)
            {
                throw new ArgumentException("'media' must name a roll from /media when printing an image.");
            }

            return (DecodeImage(request.Image, media), media);
        }

        if (request.Document is not null)
        {
            if (request.Media is not null)
            {
                request.Document.MediaId = request.Media;
            }

            return (renderer.RenderForPrint(request.Document), request.Document.Media);
        }

        var doc = BuildQuickLabel(request.Label!, request.Media, loadedMedia);
        return (renderer.RenderForPrint(doc), doc.Media);
    }

    public LabelDocument BuildQuickLabel(QuickLabel label, string? mediaId, LabelMedia? loadedMedia)
    {
        var media = (mediaId is null ? null : LabelMedia.All.FirstOrDefault(m => m.Id == mediaId)) ?? loadedMedia ?? LabelMedia.Default;
        var doc = new LabelDocument
        {
            MediaId = media.Id,
            LengthMm = Math.Clamp(label.LengthMm ?? 100, 20, 500),
        };
        doc.Orientation = doc.PreferredOrientation;
        doc.Fields.Title = label.Title ?? string.Empty;
        doc.Fields.Number = label.Number ?? string.Empty;
        doc.Fields.Contents = label.Contents ?? string.Empty;
        doc.Fields.Location = label.Location ?? string.Empty;
        doc.Fields.Date = label.Date ?? string.Empty;

        var template = label.Template is not null && Templates.Keys.Contains(label.Template)
            ? label.Template
            : media.PrintableWidthMm < 30 ? "compact" : "classic";
        Templates.Apply(doc, template);

        if (!string.IsNullOrWhiteSpace(label.Icon))
        {
            var icon = label.Icon.StartsWith("mdi:") ? label.Icon[4..] : label.Icon;
            if (icons.Exists(icon))
            {
                foreach (var el in doc.Elements.Where(e => e.Kind == ElementKind.Icon))
                {
                    el.Icon = icon;
                }
            }
        }

        return doc;
    }

    private static MonoBitmap DecodeImage(string base64, LabelMedia media)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("'image' is not valid base64.");
        }

        using var bitmap = SKBitmap.Decode(data) ?? throw new ArgumentException("'image' is not a PNG or JPEG image.");
        if (bitmap.Width != media.PrintableWidthDots)
        {
            throw new ArgumentException($"The image is {bitmap.Width} px wide; roll {media.Id} needs exactly {media.PrintableWidthDots} px.");
        }

        using var gray = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(gray))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        var mono = new MonoBitmap(gray.Width, gray.Height);
        var pixels = gray.GetPixelSpan();
        for (var y = 0; y < gray.Height; y++)
        {
            for (var x = 0; x < gray.Width; x++)
            {
                mono[x, y] = pixels[y * gray.RowBytes + x] < 128;
            }
        }

        return mono;
    }
}
