using LabelPrinter.Printing;

namespace LabelPrinter.Tests;

public class PrinterProtocolTests
{
    // Status block as returned by a QL-600 with a 62 mm endless roll.
    private static readonly byte[] Ql600Status = Convert.FromHexString(
        "80204234473000000000" + "3E0A000015000000000000000000000000000000000000".PadRight(44, '0'));

    [Fact]
    public void ParsesQl600Status()
    {
        Assert.True(PrinterStatus.TryParse(Ql600Status, out var status));
        Assert.Equal("QL-600", status!.ModelName);
        Assert.Equal(62, status.MediaWidthMm);
        Assert.Equal(MediaKind.Endless, status.MediaKind);
        Assert.False(status.HasError);
        Assert.Equal("62", LabelMedia.FromStatus(status)!.Id);
    }

    [Fact]
    public void ReportsErrorKeys()
    {
        var data = (byte[])Ql600Status.Clone();
        data[8] = 0x01;  // no media
        data[9] = 0x10;  // cover open
        PrinterStatus.TryParse(data, out var status);
        Assert.True(status!.HasError);
        Assert.Equal(["NoMedia", "CoverOpen"], status.Errors);
    }

    [Fact]
    public void RejectsGarbage() => Assert.False(PrinterStatus.TryParse(new byte[32], out _));

    [Fact]
    public void MatchesDieCutLabels()
    {
        var data = (byte[])Ql600Status.Clone();
        data[10] = 29;
        data[11] = 0x0B;
        data[17] = 90;
        PrinterStatus.TryParse(data, out var status);
        Assert.Equal("29x90", LabelMedia.FromStatus(status!)!.Id);
        Assert.True(LabelMedia.Get("29x90").Matches(status!));
        Assert.False(LabelMedia.Get("62").Matches(status!));
    }

    [Fact]
    public void EndlessLengthSubtractsFeedMargins()
    {
        var media = LabelMedia.Get("62");
        Assert.Equal((int)Math.Round(100 * LabelMedia.DotsPerMm) - 70, media.LengthDotsFor(100));
        Assert.Equal(LabelMedia.MinLengthDots, media.LengthDotsFor(5));
    }

    [Fact]
    public void EncodesJobStructure()
    {
        var media = LabelMedia.Get("62");
        var image = new MonoBitmap(media.PrintableWidthDots, 200);
        var job = QlRasterEncoder.Encode(image, media, new PrintJobOptions(Copies: 2));

        Assert.All(job.Take(200), b => Assert.Equal(0, b));
        Assert.Equal(new byte[] { 0x1B, 0x40, 0x1B, 0x69, 0x61, 0x01 }, job.Skip(200).Take(6));

        // ESC i z: flags, endless, 62 mm, length 0, 200 rows, first page
        var info = job.Skip(206).Take(13).ToArray();
        Assert.Equal(new byte[] { 0x1B, 0x69, 0x7A, 0xCE, 0x0A, 62, 0, 200, 0, 0, 0, 0, 0 }, info);

        // ESC i d margin = 35 dots
        var marginIndex = IndexOf(job, [0x1B, 0x69, 0x64]);
        Assert.Equal(35, job[marginIndex + 3] | job[marginIndex + 4] << 8);

        var rowBytes = 200 * (3 + 90);
        var perPage = 13 + 4 + 4 + 4 + 5 + rowBytes + 1;
        Assert.Equal(206 + 2 * perPage, job.Length);
        Assert.Equal(0x0C, job[206 + perPage - 1]);
        Assert.Equal(0x1A, job[^1]);
        Assert.Equal(1, job[206 + perPage + 11]); // second page flag
    }

    [Fact]
    public void MirrorsAndOffsetsRasterLines()
    {
        var media = LabelMedia.Get("62");
        var image = new MonoBitmap(media.PrintableWidthDots, LabelMedia.MinLengthDots);
        image[0, 0] = true;                       // leftmost printable dot
        image[media.PrintableWidthDots - 1, 1] = true; // rightmost printable dot

        var rows = QlRasterEncoder.EncodeRows(image, media);
        Assert.Equal(new byte[] { 0x67, 0x00, 90 }, rows.Take(3));

        // left = 720 - 696 - 12 = 12; mirrored dot = 719 - 12 = 707 → byte 88, bit 3
        var row0 = rows.Skip(3).Take(90).ToArray();
        Assert.Equal(0x10, row0[88]);
        Assert.Equal(1, row0.Count(b => b != 0));

        // rightmost: 719 - (12 + 695) = 12 → byte 1, bit 4
        var row1 = rows.Skip(93 + 3).Take(90).ToArray();
        Assert.Equal(0x08, row1[1]);
    }

    [Fact]
    public void RejectsWrongWidth()
    {
        var media = LabelMedia.Get("62");
        Assert.Throws<ArgumentException>(() => QlRasterEncoder.Encode(new MonoBitmap(100, 300), media, new PrintJobOptions()));
    }

    [Fact]
    public void RotatesClockwise()
    {
        var image = new MonoBitmap(3, 2);
        image[0, 0] = true; // top left
        var rotated = image.RotateClockwise();
        Assert.Equal(2, rotated.Width);
        Assert.Equal(3, rotated.Height);
        Assert.True(rotated[1, 0]); // top right
    }

    [Fact]
    public void StatusStream_KeepsSecondBlockOfOneTransfer()
    {
        // "Phase change" and "printing completed" arrive in one 64-byte USB transfer.
        var phase = Ql600Status[..PrinterStatus.Length];
        phase[18] = (byte)StatusType.PhaseChange;
        var done = Ql600Status[..PrinterStatus.Length];
        done[18] = (byte)StatusType.PrintingCompleted;

        var stream = new StatusStream();
        stream.Append([.. phase, .. done]);

        Assert.True(stream.TryTake(out var first));
        Assert.Equal(StatusType.PhaseChange, first!.Type);
        Assert.True(stream.TryTake(out var second));
        Assert.Equal(StatusType.PrintingCompleted, second!.Type);
        Assert.False(stream.TryTake(out _));
    }

    [Fact]
    public void StatusStream_SkipsNoiseAndJoinsSplitBlocks()
    {
        var block = Ql600Status[..PrinterStatus.Length];
        var stream = new StatusStream();
        stream.Append([0x00, 0x80, 0x13, .. block.AsSpan(0, 10)]);
        Assert.False(stream.TryTake(out _));
        stream.Append(block.AsSpan(10));
        Assert.True(stream.TryTake(out var status));
        Assert.Equal("QL-600", status!.ModelName);
        Assert.Equal(0, stream.Buffered);
    }

    private static PrinterStatus Status(StatusType type, byte phase = 0, byte error1 = 0)
    {
        var data = Ql600Status[..PrinterStatus.Length];
        data[8] = error1;
        data[18] = (byte)type;
        data[19] = phase;
        PrinterStatus.TryParse(data, out var status);
        return status!;
    }

    [Fact]
    public void JobProgress_FinishesWhenEveryLabelIsConfirmed()
    {
        var progress = new JobProgress(2) { AllSent = true };
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        Assert.False(progress.Finished);
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        Assert.True(progress.Finished);
        Assert.Null(progress.Error);
    }

    [Fact]
    public void JobProgress_FinishesWhenPrinterIsIdleAfterLostConfirmations()
    {
        // QL-600 log: 3 labels, only one "printing completed" arrived, then the printer waits for data again.
        var progress = new JobProgress(3);
        progress.Add(Status(StatusType.PhaseChange, phase: 1));
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        progress.Add(Status(StatusType.PhaseChange, phase: 0));
        Assert.False(progress.Finished); // job still being sent: the printer may only wait between labels

        progress.AllSent = true;
        progress.Add(Status(StatusType.PhaseChange, phase: 0));
        Assert.True(progress.Finished);
        Assert.Equal(1, progress.Completed);
    }

    [Fact]
    public void JobProgress_PauseBetweenLabelsIsNotTheEnd()
    {
        // QL-600 log, 3 labels: the messages arrive in one batch after the job was sent.
        var progress = new JobProgress(3) { AllSent = true };
        progress.Add(Status(StatusType.PhaseChange, phase: 1));
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        progress.Add(Status(StatusType.PhaseChange, phase: 0));
        Assert.True(progress.Idle);
        progress.Add(Status(StatusType.PhaseChange, phase: 1)); // next label starts
        Assert.False(progress.Finished);
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        progress.Add(Status(StatusType.PhaseChange, phase: 0));
        progress.Add(Status(StatusType.PhaseChange, phase: 1));
        Assert.False(progress.Finished);
        progress.Add(Status(StatusType.PrintingCompleted, phase: 1));
        Assert.True(progress.Finished);
    }

    [Fact]
    public void JobProgress_IdleWithoutAnyLabelIsNotTheEnd()
    {
        var progress = new JobProgress(1) { AllSent = true };
        progress.Add(Status(StatusType.PhaseChange, phase: 0));
        Assert.False(progress.Finished);
    }

    [Fact]
    public void JobProgress_StopsOnError()
    {
        var progress = new JobProgress(3);
        progress.Add(Status(StatusType.Error, error1: 0x01));
        Assert.True(progress.Finished);
        Assert.Equal(["NoMedia"], progress.Error!.Errors);
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        for (var i = 0; i <= data.Length - pattern.Length; i++)
        {
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
            {
                return i;
            }
        }

        return -1;
    }
}
