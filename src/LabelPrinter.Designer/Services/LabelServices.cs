using System.Collections.Concurrent;
using LabelPrinter.Api;
using LabelPrinter.Model;
using LabelPrinter.Printers;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;

namespace LabelPrinter.Services;

/// <summary>The label currently open in the designer; survives switching between pages.</summary>
public sealed class EditorSession
{
    public LabelDocument? Document { get; set; }

    public bool Dirty { get; set; }

    public string? SelectedId { get; set; }

    public double Zoom { get; set; } = 8;

    /// <summary>The user picked a zoom level; until then a phone gets <see cref="PhoneZoom"/>.</summary>
    public bool ZoomChosen { get; set; }

    /// <summary>Default zoom on phones: 50 %.</summary>
    public const double PhoneZoom = 4;

    /// <summary>Opened on a phone (from the user agent).</summary>
    public bool Compact { get; set; }

    /// <summary>Label preview shown on narrow screens; hidden there by default (CSS ignores it on wide screens).</summary>
    public bool ShowStage { get; set; }

    public bool Snap { get; set; } = true;

    /// <summary>Key of the chosen printer (see <see cref="PrinterEntry.Key"/>).</summary>
    public string? PrinterKey { get; set; }
}

/// <summary>Renders a label locally and sends the bitmap to the chosen printer.</summary>
public sealed class LabelPrintService(LabelRenderer renderer, PrinterRegistry printers)
{
    public Task<PrintResult> PrintAsync(LabelDocument doc, string? printerKey, int copies, bool ignoreMediaMismatch = false)
    {
        if (printerKey is null || printers.Find(printerKey) is null)
        {
            return Task.FromResult(new PrintResult(false, "perr.noPrinter"));
        }

        var image = renderer.RenderForPrint(doc);
        return printers.PrintAsync(printerKey, image, doc.Media, new PrintJobOptions(Copies: copies), ignoreMediaMismatch);
    }
}

/// <summary>Small preview images for the box list, cached per label version.</summary>
public sealed class ThumbnailCache(LabelRenderer renderer)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Modified, string Url)> _cache = new();

    public string Get(LabelDocument doc)
    {
        if (_cache.TryGetValue(doc.Id, out var entry) && entry.Modified == doc.Modified)
        {
            return entry.Url;
        }

        var url = renderer.RenderDataUrl(doc, scale: 2);
        _cache[doc.Id] = (doc.Modified, url);
        return url;
    }
}
