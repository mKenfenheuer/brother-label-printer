using System.Text.Json;
using System.Text.Json.Serialization;
using LabelPrinter.Model;

namespace LabelPrinter.Api;

/// <summary>JSON settings shared by the print server, the designer and the Home Assistant integration.</summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        return options;
    }
}

public enum PrinterState
{
    Ready,
    Printing,
    NoMedia,
    Error,
    Offline,
}

/// <summary>A printer as reported by a print server.</summary>
public sealed record PrinterInfo(
    string Id,
    string Name,
    string Model,
    string Serial,
    PrinterState State,
    string? MediaId,
    string? MediaName,
    int MediaWidthMm,
    int MediaLengthMm,
    IReadOnlyList<string> Errors,
    string? ErrorKey,
    string? ErrorDetail,
    DateTimeOffset Updated)
{
    public bool Online => State != PrinterState.Offline;

    public bool CanPrint => State == PrinterState.Ready;
}

public sealed record ServerInfo(
    string ServerId,
    string Name,
    string Version,
    IReadOnlyList<PrinterInfo> Printers,
    string? UsbError);

/// <summary>
/// A print job. Exactly one of <see cref="Image"/>, <see cref="Document"/> or <see cref="Label"/> is set.
/// </summary>
public sealed class PrintRequest
{
    /// <summary>Base64 PNG in print orientation; its width must equal the printable width of <see cref="Media"/>.</summary>
    public string? Image { get; set; }

    /// <summary>Roll id (see /media). Required with <see cref="Image"/>, optional otherwise.</summary>
    public string? Media { get; set; }

    /// <summary>A complete label as saved by the designer; the server renders it.</summary>
    public LabelDocument? Document { get; set; }

    /// <summary>A label built from a template and box fields, e.g. from a Home Assistant automation.</summary>
    public QuickLabel? Label { get; set; }

    public int Copies { get; set; } = 1;

    public bool CutEach { get; set; } = true;

    public bool IgnoreMediaMismatch { get; set; }
}

public sealed class QuickLabel
{
    public string? Template { get; set; }

    public string? Title { get; set; }

    public string? Number { get; set; }

    public string? Contents { get; set; }

    public string? Location { get; set; }

    public string? Date { get; set; }

    public string? Icon { get; set; }

    /// <summary>Total length for endless rolls in mm (default 100).</summary>
    public double? LengthMm { get; set; }
}

public sealed record PrintResult(bool Success, string MessageKey, string? Detail = null);

public sealed record MediaInfo(string Id, string Name, string Shape, int WidthMm, int LengthMm);
