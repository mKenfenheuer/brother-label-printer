using System.Text.Json.Serialization;
using LabelPrinter.Printing;

namespace LabelPrinter.Model;

public enum ElementKind
{
    Text,
    Icon,
    Qr,
    Frame,
    Line,
    Image,
}

public enum HAlign
{
    Left,
    Center,
    Right,
}

public enum VAlign
{
    Top,
    Middle,
    Bottom,
}

public enum LabelOrientation
{
    /// <summary>Text runs along the tape (typical for box labels).</summary>
    Landscape,

    /// <summary>Text runs across the tape.</summary>
    Portrait,
}

/// <summary>
/// One object on a label. Position and size are in millimetres, relative to the top left
/// corner of the printable area in design orientation.
/// </summary>
public sealed class LabelElement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    public ElementKind Kind { get; set; }

    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; } = 20;

    public double H { get; set; } = 10;

    /// <summary>0, 90, 180 or 270 degrees; the content is rotated inside the box.</summary>
    public int Rotation { get; set; }

    /// <summary>White on black.</summary>
    public bool Invert { get; set; }

    // Text
    public string Text { get; set; } = string.Empty;

    public string Font { get; set; } = "inter";

    public bool Bold { get; set; }

    /// <summary>Maximum font size in points; with <see cref="AutoFit"/> the text shrinks to fit the box.</summary>
    public double FontSize { get; set; } = 24;

    public bool AutoFit { get; set; } = true;

    public bool Wrap { get; set; } = true;

    public HAlign Align { get; set; } = HAlign.Left;

    public VAlign VAlign { get; set; } = VAlign.Middle;

    public double LineSpacing { get; set; } = 1.1;

    // Icon
    public string Icon { get; set; } = "package";

    public double StrokeWidth { get; set; } = 2;

    // QR uses Text as its content.

    // Frame / line
    public double Thickness { get; set; } = 0.5;

    public double Radius { get; set; }

    public bool Filled { get; set; }

    // Image
    public string? ImageData { get; set; }

    public bool Dither { get; set; } = true;

    public LabelElement Clone()
    {
        var copy = (LabelElement)MemberwiseClone();
        copy.Id = Guid.NewGuid().ToString("N")[..10];
        return copy;
    }
}

/// <summary>Box data that text elements can reference with placeholders such as {title}.</summary>
public sealed class BoxFields
{
    public string Title { get; set; } = string.Empty;

    public string Number { get; set; } = string.Empty;

    public string Contents { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Date { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;
}

public sealed class LabelDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset Modified { get; set; } = DateTimeOffset.Now;

    public BoxFields Fields { get; set; } = new();

    public string MediaId { get; set; } = LabelMedia.Default.Id;

    /// <summary>Total label length for endless rolls, including the printer's feed margins.</summary>
    public double LengthMm { get; set; } = 100;

    public LabelOrientation Orientation { get; set; } = LabelOrientation.Landscape;

    /// <summary>Gray level (0–255) below which a pixel is printed black.</summary>
    public int Threshold { get; set; } = 140;

    public string Template { get; set; } = "classic";

    public List<LabelElement> Elements { get; set; } = [];

    [JsonIgnore]
    public LabelMedia Media => LabelMedia.Get(MediaId);

    /// <summary>The orientation that makes the design wider than tall (e.g. portrait for 62 × 29 mm).</summary>
    [JsonIgnore]
    public LabelOrientation PreferredOrientation
        => Media.IsEndless || Media.LengthMm >= Media.WidthMm ? LabelOrientation.Landscape : LabelOrientation.Portrait;

    /// <summary>Printable area in dots, in print orientation (width across the tape).</summary>
    [JsonIgnore]
    public (int Across, int Along) PrintDots => (Media.PrintableWidthDots, Media.LengthDotsFor(LengthMm));

    /// <summary>Printable area in dots, in design orientation.</summary>
    [JsonIgnore]
    public (int Width, int Height) DesignDots
    {
        get
        {
            var (across, along) = PrintDots;
            return Orientation == LabelOrientation.Landscape ? (along, across) : (across, along);
        }
    }

    [JsonIgnore]
    public double DesignWidthMm => DesignDots.Width / LabelMedia.DotsPerMm;

    [JsonIgnore]
    public double DesignHeightMm => DesignDots.Height / LabelMedia.DotsPerMm;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Fields.Title) ? "—" : Fields.Title;

    /// <summary>Settings for label files on disk (readable enum names).</summary>
    public static readonly System.Text.Json.JsonSerializerOptions FileJson = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public LabelDocument Clone()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(this, FileJson);
        return System.Text.Json.JsonSerializer.Deserialize<LabelDocument>(json, FileJson)!;
    }

    /// <summary>Replaces {title}, {number}, … (also German: {titel}, {nummer}, {inhalt}, {ort}, {datum}).</summary>
    public string Resolve(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('{'))
        {
            return text;
        }

        var f = Fields;
        return text
            .Replace("{title}", f.Title, StringComparison.OrdinalIgnoreCase)
            .Replace("{titel}", f.Title, StringComparison.OrdinalIgnoreCase)
            .Replace("{number}", f.Number, StringComparison.OrdinalIgnoreCase)
            .Replace("{nummer}", f.Number, StringComparison.OrdinalIgnoreCase)
            .Replace("{contents}", f.Contents, StringComparison.OrdinalIgnoreCase)
            .Replace("{inhalt}", f.Contents, StringComparison.OrdinalIgnoreCase)
            .Replace("{location}", f.Location, StringComparison.OrdinalIgnoreCase)
            .Replace("{ort}", f.Location, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", f.Date, StringComparison.OrdinalIgnoreCase)
            .Replace("{datum}", f.Date, StringComparison.OrdinalIgnoreCase)
            .Replace("{note}", f.Note, StringComparison.OrdinalIgnoreCase)
            .Replace("{notiz}", f.Note, StringComparison.OrdinalIgnoreCase)
            .Replace("{category}", f.Category, StringComparison.OrdinalIgnoreCase)
            .Replace("{kategorie}", f.Category, StringComparison.OrdinalIgnoreCase);
    }
}
