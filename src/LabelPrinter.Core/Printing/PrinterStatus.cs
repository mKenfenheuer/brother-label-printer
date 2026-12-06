namespace LabelPrinter.Printing;

public enum MediaKind : byte
{
    None = 0x00,
    Endless = 0x0A,
    DieCut = 0x0B,
}

public enum StatusType : byte
{
    Reply = 0x00,
    PrintingCompleted = 0x01,
    Error = 0x02,
    TurnedOff = 0x04,
    Notification = 0x05,
    PhaseChange = 0x06,
}

/// <summary>Parsed 32-byte status block of a Brother QL printer.</summary>
public sealed record PrinterStatus(
    byte ModelCode,
    byte Error1,
    byte Error2,
    int MediaWidthMm,
    MediaKind MediaKind,
    int MediaLengthMm,
    StatusType Type,
    byte Phase)
{
    public const int Length = 32;

    public static readonly IReadOnlyDictionary<byte, string> Models = new Dictionary<byte, string>
    {
        [0x4F] = "QL-500/550", [0x31] = "QL-560", [0x32] = "QL-570", [0x33] = "QL-580N",
        [0x47] = "QL-600", [0x51] = "QL-650TD", [0x35] = "QL-700", [0x36] = "QL-710W",
        [0x37] = "QL-720NW", [0x38] = "QL-800", [0x39] = "QL-810W", [0x41] = "QL-820NWB",
        [0x50] = "QL-1050", [0x34] = "QL-1060N", [0x43] = "QL-1100", [0x44] = "QL-1100NWB",
        [0x45] = "QL-1115NWB",
    };

    private static readonly string[] Error1Texts =
    [
        "NoMedia", "EndOfMedia", "CutterJam", "", "MainUnitInUse",
        "TurnedOff", "HighVoltage", "Fan",
    ];

    private static readonly string[] Error2Texts =
    [
        "WrongMedia", "BufferFull", "Communication", "BufferFull",
        "CoverOpen", "Cancelled", "FeedError", "System",
    ];

    public string ModelName => Models.TryGetValue(ModelCode, out var name) ? name : $"0x{ModelCode:X2}";

    public bool HasError => Error1 != 0 || Error2 != 0 || Type == StatusType.Error;

    public bool HasMedia => MediaKind != MediaKind.None && MediaWidthMm > 0;

    /// <summary>Error keys (see Loc, prefix "err.").</summary>
    public IReadOnlyList<string> Errors
    {
        get
        {
            var list = new List<string>();
            for (var bit = 0; bit < 8; bit++)
            {
                if ((Error1 & (1 << bit)) != 0 && Error1Texts[bit].Length > 0)
                {
                    list.Add(Error1Texts[bit]);
                }

                if ((Error2 & (1 << bit)) != 0 && !list.Contains(Error2Texts[bit]))
                {
                    list.Add(Error2Texts[bit]);
                }
            }

            return list;
        }
    }

    public static bool TryParse(ReadOnlySpan<byte> data, out PrinterStatus? status)
    {
        status = null;
        if (data.Length < Length || data[0] != 0x80 || data[1] != 0x20 || data[2] != 0x42)
        {
            return false;
        }

        status = new PrinterStatus(
            ModelCode: data[4],
            Error1: data[8],
            Error2: data[9],
            MediaWidthMm: data[10],
            MediaKind: Enum.IsDefined(typeof(MediaKind), data[11]) ? (MediaKind)data[11] : MediaKind.None,
            MediaLengthMm: data[17],
            Type: (StatusType)data[18],
            Phase: data[19]);
        return true;
    }
}
