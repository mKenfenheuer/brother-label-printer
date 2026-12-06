namespace LabelPrinter.Printing;

public enum MediaShape
{
    Endless,
    Rectangle,
    Round,
}

/// <summary>
/// A Brother DK roll. Dot values refer to 300 dpi and the 720-dot print head of the
/// QL-5xx/6xx/7xx/8xx series.
/// </summary>
public sealed record LabelMedia(
    string Id,
    string Name,
    MediaShape Shape,
    int WidthMm,
    int LengthMm,
    int PrintableWidthDots,
    int PrintableLengthDots,
    int RightOffsetDots,
    int FeedMarginDots)
{
    public const double Dpi = 300.0;
    public const double DotsPerMm = Dpi / 25.4;
    public const int HeadDots = 720;
    public const int MinLengthDots = 150;
    public const int MaxLengthDots = 11811;

    public bool IsEndless => Shape == MediaShape.Endless;

    public MediaKind Kind => IsEndless ? MediaKind.Endless : MediaKind.DieCut;

    public double PrintableWidthMm => PrintableWidthDots / DotsPerMm;

    public static readonly IReadOnlyList<LabelMedia> All =
    [
        new("62", "62 mm endless (DK-22205 / DK-44205)", MediaShape.Endless, 62, 0, 696, 0, 12, 35),
        new("54", "54 mm endless (DK-N55224)", MediaShape.Endless, 54, 0, 590, 0, 0, 35),
        new("50", "50 mm endless (DK-22223)", MediaShape.Endless, 50, 0, 554, 0, 12, 35),
        new("38", "38 mm endless (DK-22225)", MediaShape.Endless, 38, 0, 413, 0, 12, 35),
        new("29", "29 mm endless (DK-22210)", MediaShape.Endless, 29, 0, 306, 0, 6, 35),
        new("12", "12 mm endless (DK-22214)", MediaShape.Endless, 12, 0, 106, 0, 29, 35),
        new("62x100", "62 × 100 mm (DK-11202)", MediaShape.Rectangle, 62, 100, 696, 1109, 12, 0),
        new("62x29", "62 × 29 mm (DK-11209)", MediaShape.Rectangle, 62, 29, 696, 271, 12, 0),
        new("52x29", "52 × 29 mm", MediaShape.Rectangle, 52, 29, 578, 271, 0, 0),
        new("39x48", "39 × 48 mm", MediaShape.Rectangle, 39, 48, 425, 495, 6, 0),
        new("38x90", "38 × 90 mm (DK-11208)", MediaShape.Rectangle, 38, 90, 413, 991, 12, 0),
        new("29x90", "29 × 90 mm (DK-11201)", MediaShape.Rectangle, 29, 90, 306, 991, 6, 0),
        new("29x42", "29 × 42 mm", MediaShape.Rectangle, 29, 42, 306, 425, 6, 0),
        new("23x23", "23 × 23 mm (DK-11221)", MediaShape.Rectangle, 23, 23, 202, 202, 42, 0),
        new("17x87", "17 × 87 mm (DK-11203)", MediaShape.Rectangle, 17, 87, 165, 956, 0, 0),
        new("17x54", "17 × 54 mm (DK-11204)", MediaShape.Rectangle, 17, 54, 165, 566, 0, 0),
        new("d58", "Ø 58 mm round (DK-11207)", MediaShape.Round, 58, 58, 618, 618, 51, 0),
        new("d24", "Ø 24 mm round (DK-11218)", MediaShape.Round, 24, 24, 236, 236, 42, 0),
    ];

    public static LabelMedia Default => All[0];

    public static LabelMedia Get(string? id) => All.FirstOrDefault(m => m.Id == id) ?? Default;

    /// <summary>Finds the catalog entry for the roll the printer reports.</summary>
    public static LabelMedia? FromStatus(PrinterStatus status)
    {
        if (!status.HasMedia)
        {
            return null;
        }

        if (status.MediaKind == MediaKind.Endless)
        {
            return All.FirstOrDefault(m => m.IsEndless && m.WidthMm == status.MediaWidthMm);
        }

        return All.FirstOrDefault(m => !m.IsEndless && m.WidthMm == status.MediaWidthMm && m.LengthMm == status.MediaLengthMm)
            ?? All.FirstOrDefault(m => !m.IsEndless && m.WidthMm == status.MediaWidthMm);
    }

    public bool Matches(PrinterStatus status)
    {
        if (!status.HasMedia || status.MediaKind != Kind || status.MediaWidthMm != WidthMm)
        {
            return false;
        }

        return IsEndless || status.MediaLengthMm == 0 || status.MediaLengthMm == LengthMm;
    }

    /// <summary>Number of raster lines for a label of the given total length (endless rolls only).</summary>
    public int LengthDotsFor(double totalLengthMm)
    {
        if (!IsEndless)
        {
            return PrintableLengthDots;
        }

        var dots = (int)Math.Round(totalLengthMm * DotsPerMm) - 2 * FeedMarginDots;
        return Math.Clamp(dots, MinLengthDots, MaxLengthDots);
    }
}
