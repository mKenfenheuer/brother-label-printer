namespace LabelPrinter.Printing;

/// <summary>Follows the status messages of one print job and decides when it has finished.</summary>
internal sealed class JobProgress(int copies)
{
    /// <summary>Phase "waiting to receive": the printer is idle again.</summary>
    public const byte PhaseReceiving = 0x00;

    public int Copies { get; } = copies;

    public int Completed { get; private set; }

    public PrinterStatus? Error { get; private set; }

    public PrinterStatus? Last { get; private set; }

    /// <summary>Set once the printer has accepted every byte of the job.</summary>
    public bool AllSent { get; set; }

    /// <summary>
    /// The printer is back at "waiting to receive" after the whole job was sent and at least one
    /// label was done. It also pauses there between labels, so this only means the end of the job
    /// when no further message follows (see <see cref="UsbPrinterManager"/>).
    /// </summary>
    public bool Idle { get; private set; }

    /// <summary>
    /// The job is over: an error, a completion for every label, or the printer stayed idle.
    /// The last case covers completion messages the printer dropped.
    /// </summary>
    public bool Finished => Error is not null || Completed >= Copies || Idle;

    public void Add(PrinterStatus status)
    {
        Last = status;
        Idle = false;
        if (status.Type == StatusType.Error || status.HasError)
        {
            Error = status;
        }
        else if (status.Type == StatusType.PrintingCompleted)
        {
            Completed++;
        }
        else if (status.Type == StatusType.PhaseChange && status.Phase == PhaseReceiving && AllSent && Completed > 0)
        {
            Idle = true;
        }
    }
}
