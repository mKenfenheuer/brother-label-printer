namespace LabelPrinter.Printing;

/// <summary>
/// Splits the bytes from the printer's IN endpoint into 32-byte status blocks. One USB transfer can
/// carry several blocks (e.g. "phase change" and "printing completed"), and a block can span two transfers.
/// </summary>
internal sealed class StatusStream
{
    private static readonly byte[] Header = [0x80, 0x20, 0x42];
    private readonly List<byte> _bytes = new(96);

    public int Buffered => _bytes.Count;

    public void Append(ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            _bytes.Add(b);
        }
    }

    public void Clear() => _bytes.Clear();

    public bool TryTake(out PrinterStatus? status)
    {
        status = null;
        SkipToHeader();
        if (_bytes.Count < PrinterStatus.Length)
        {
            return false;
        }

        var block = _bytes.GetRange(0, PrinterStatus.Length).ToArray();
        _bytes.RemoveRange(0, PrinterStatus.Length);
        return PrinterStatus.TryParse(block, out status);
    }

    /// <summary>Drops bytes before the next header; keeps a partial header at the end.</summary>
    private void SkipToHeader()
    {
        var start = 0;
        while (start < _bytes.Count && !HeaderAt(start))
        {
            start++;
        }

        _bytes.RemoveRange(0, start);
    }

    private bool HeaderAt(int index)
    {
        for (var i = 0; i < Header.Length && index + i < _bytes.Count; i++)
        {
            if (_bytes[index + i] != Header[i])
            {
                return false;
            }
        }

        return true;
    }
}
