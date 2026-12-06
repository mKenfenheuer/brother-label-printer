using System.Buffers.Binary;

namespace LabelPrinter.Printing;

/// <summary>
/// A 1-bit raster image in print orientation: <see cref="Width"/> runs across the tape and
/// equals the printable width of the media; each row is one raster line in feed direction.
/// </summary>
public sealed class MonoBitmap
{
    private readonly bool[] _pixels;

    public MonoBitmap(int width, int height)
    {
        Width = width;
        Height = height;
        _pixels = new bool[width * height];
    }

    public int Width { get; }

    public int Height { get; }

    public bool this[int x, int y]
    {
        get => _pixels[y * Width + x];
        set => _pixels[y * Width + x] = value;
    }

    /// <summary>Rotates by 90° clockwise.</summary>
    public MonoBitmap RotateClockwise()
    {
        var result = new MonoBitmap(Height, Width);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                result[Height - 1 - y, x] = this[x, y];
            }
        }

        return result;
    }
}

public sealed record PrintJobOptions(int Copies = 1, bool CutEach = true, bool HighQuality = true);

/// <summary>
/// Builds the raster command stream understood by Brother QL label printers
/// (QL-600 and the other models with a 720-dot / 90-byte head).
/// </summary>
public static class QlRasterEncoder
{
    public const int BytesPerRow = LabelMedia.HeadDots / 8;
    private const int InvalidateBytes = 200;

    public static byte[] StatusRequest()
    {
        var data = new List<byte>(InvalidateBytes + 5);
        data.AddRange(new byte[InvalidateBytes]);
        data.AddRange([0x1B, 0x40]);       // ESC @  initialize
        data.AddRange([0x1B, 0x69, 0x53]); // ESC i S status request
        return data.ToArray();
    }

    public static byte[] Encode(MonoBitmap image, LabelMedia media, PrintJobOptions options)
    {
        if (image.Width != media.PrintableWidthDots)
        {
            throw new ArgumentException($"Image width {image.Width} does not match the printable width {media.PrintableWidthDots} of {media.Id}.");
        }

        if (image.Height < LabelMedia.MinLengthDots || image.Height > LabelMedia.MaxLengthDots)
        {
            throw new ArgumentException($"Label length of {image.Height} dots is outside {LabelMedia.MinLengthDots}–{LabelMedia.MaxLengthDots}.");
        }

        var copies = Math.Clamp(options.Copies, 1, 100);
        var rows = EncodeRows(image, media);
        var stream = new MemoryStream(rows.Length * copies + 512);

        stream.Write(new byte[InvalidateBytes]);
        stream.Write([0x1B, 0x40]);             // ESC @    initialize
        stream.Write([0x1B, 0x69, 0x61, 0x01]); // ESC i a  switch to raster mode

        Span<byte> info = stackalloc byte[13];
        Span<byte> margin = stackalloc byte[5];
        for (var page = 0; page < copies; page++)
        {
            // ESC i z: print information (media kind, width, length, raster count, page)
            var validFlags = (byte)(0x80 | 0x02 | 0x04 | 0x08 | (options.HighQuality ? 0x40 : 0x00));
            info[0] = 0x1B;
            info[1] = 0x69;
            info[2] = 0x7A;
            info[3] = validFlags;
            info[4] = (byte)media.Kind;
            info[5] = (byte)media.WidthMm;
            info[6] = (byte)(media.IsEndless ? 0 : media.LengthMm);
            BinaryPrimitives.WriteUInt32LittleEndian(info[7..11], (uint)image.Height);
            info[11] = (byte)(page == 0 ? 0 : 1);
            info[12] = 0;
            stream.Write(info);

            stream.Write([0x1B, 0x69, 0x4D, (byte)(options.CutEach ? 0x40 : 0x00)]); // ESC i M  auto cut
            stream.Write([0x1B, 0x69, 0x41, 0x01]);                                     // ESC i A  cut every label
            stream.Write([0x1B, 0x69, 0x4B, 0x08]);                                     // ESC i K  cut at end
            margin[0] = 0x1B;                                                           // ESC i d  feed margin
            margin[1] = 0x69;
            margin[2] = 0x64;
            BinaryPrimitives.WriteUInt16LittleEndian(margin[3..], (ushort)media.FeedMarginDots);
            stream.Write(margin);

            stream.Write(rows);
            stream.WriteByte(page == copies - 1 ? (byte)0x1A : (byte)0x0C); // print (last page / next page)
        }

        return stream.ToArray();
    }

    /// <summary>Raster lines ("g" commands), uncompressed. The head prints mirrored, right offset first.</summary>
    internal static byte[] EncodeRows(MonoBitmap image, LabelMedia media)
    {
        var rows = new byte[image.Height * (3 + BytesPerRow)];
        var left = LabelMedia.HeadDots - image.Width - media.RightOffsetDots;
        var offset = 0;

        for (var y = 0; y < image.Height; y++)
        {
            rows[offset++] = 0x67;
            rows[offset++] = 0x00;
            rows[offset++] = BytesPerRow;
            for (var x = 0; x < image.Width; x++)
            {
                if (!image[x, y])
                {
                    continue;
                }

                var dot = LabelMedia.HeadDots - 1 - (left + x);
                rows[offset + dot / 8] |= (byte)(0x80 >> (dot % 8));
            }

            offset += BytesPerRow;
        }

        return rows;
    }
}
