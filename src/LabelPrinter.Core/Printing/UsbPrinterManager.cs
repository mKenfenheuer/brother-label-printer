using System.Collections.Concurrent;
using System.Diagnostics;
using LabelPrinter.Api;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LabelPrinter.Printing;

public sealed class UsbOptions
{
    /// <summary>Use USB printers attached to this machine.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>USB product ID filter, e.g. 0x20C0 (8384) for the QL-600. 0 accepts any Brother "QL-…" printer.</summary>
    public int ProductId { get; set; }

    /// <summary>Explicit path to libusb-1.0 if it is not found automatically.</summary>
    public string? LibUsbPath { get; set; }

    /// <summary>Seconds between status queries. 0 disables polling.</summary>
    public int PollSeconds { get; set; } = 5;

    /// <summary>Optional display names per serial number, e.g. { "000A1B234567": "Keller" }.</summary>
    public Dictionary<string, string> Names { get; set; } = [];
}

/// <summary>
/// Owns all Brother QL printers on the local USB bus. Each printer has its own lock, so two printers
/// print in parallel; a device is opened per operation, so replugging needs no restart.
/// </summary>
public sealed class UsbPrinterManager : BackgroundService
{
    private readonly UsbOptions _options;
    private readonly ILogger<UsbPrinterManager> _logger;
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private readonly Dictionary<string, UsbPrinterInfo> _descriptorCache = [];
    private readonly Dictionary<string, Entry> _printers = [];
    private readonly Lock _stateLock = new();
    private IntPtr _context;

    public UsbPrinterManager(IOptions<UsbOptions> options, ILogger<UsbPrinterManager> logger)
    {
        _options = options.Value;
        _logger = logger;
        if (!_options.Enabled)
        {
            UsbError = "disabled";
            return;
        }

        LibUsb.InstallResolver(_options.LibUsbPath);
        try
        {
            var rc = LibUsb.libusb_init(out _context);
            if (rc != LibUsb.Success)
            {
                UsbError = LibUsb.ErrorName(rc);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            UsbError = ex.Message;
            _logger.LogError("libusb-1.0 could not be loaded: {Message}", ex.Message);
        }
    }

    /// <summary>Why USB is unavailable ("disabled", or the libusb error), or null.</summary>
    public string? UsbError { get; }

    public event Action? Changed;

    public IReadOnlyList<PrinterInfo> Printers
    {
        get
        {
            lock (_stateLock)
            {
                return _printers.Values.Select(e => e.Info).OrderBy(p => p.Name).ThenBy(p => p.Id).ToList();
            }
        }
    }

    public PrinterInfo? Get(string id)
    {
        lock (_stateLock)
        {
            return _printers.TryGetValue(id, out var entry) ? entry.Info : null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (UsbError is not null)
        {
            return;
        }

        await RefreshAsync(stoppingToken);
        if (_options.PollSeconds <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.PollSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Printer scan failed");
            }
        }
    }

    /// <summary>Finds printers and queries the status of every printer that is not printing.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (UsbError is not null)
        {
            return;
        }

        await _scanLock.WaitAsync(cancellationToken);
        try
        {
            var found = await Task.Run(() => UsbPrinterConnection.Enumerate(_context, (ushort)_options.ProductId, _descriptorCache), cancellationToken);
            var seen = new HashSet<string>();
            foreach (var usb in found)
            {
                seen.Add(usb.Id);
                var entry = GetOrAdd(usb);
                if (!usb.Accessible)
                {
                    Update(entry, Offline(entry, "permission", "No permission to open the USB device."));
                    continue;
                }

                if (!await entry.Lock.WaitAsync(0, cancellationToken))
                {
                    continue; // printing right now
                }

                try
                {
                    Update(entry, await Task.Run(() => QueryStatus(entry), cancellationToken));
                }
                finally
                {
                    entry.Lock.Release();
                }
            }

            List<Entry> missing;
            lock (_stateLock)
            {
                missing = _printers.Values.Where(e => !seen.Contains(e.Info.Id) && e.Info.State != PrinterState.Offline).ToList();
            }

            foreach (var entry in missing)
            {
                Update(entry, Offline(entry, "notFound", null));
            }
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private Entry GetOrAdd(UsbPrinterInfo usb)
    {
        lock (_stateLock)
        {
            if (_printers.TryGetValue(usb.Id, out var entry))
            {
                entry.Usb = usb;
                return entry;
            }

            var name = _options.Names.TryGetValue(usb.Id, out var alias) ? alias : $"{usb.Product} {usb.Serial}".Trim();
            entry = new Entry(usb, new PrinterInfo(usb.Id, name, usb.Product, usb.Serial, PrinterState.Offline, null, null, 0, 0, [], null, null, DateTimeOffset.Now));
            _printers[usb.Id] = entry;
            return entry;
        }
    }

    private PrinterInfo QueryStatus(Entry entry)
    {
        try
        {
            using var connection = UsbPrinterConnection.Open(_context, entry.Usb);
            if (connection is null)
            {
                return Offline(entry, "notFound", null);
            }

            return FromStatus(entry, connection.RequestStatus(), busy: false);
        }
        catch (PrinterException ex)
        {
            _logger.LogDebug("Status of {Printer} failed: {Message}", entry.Info.Id, ex.Message);
            return Offline(entry, ex.Key, ex.Message);
        }
    }

    public async Task<PrintResult> PrintAsync(string printerId, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch, CancellationToken cancellationToken = default)
    {
        if (UsbError is not null)
        {
            return new PrintResult(false, "perr.libusb", UsbError);
        }

        Entry? entry;
        lock (_stateLock)
        {
            _printers.TryGetValue(printerId, out entry);
        }

        if (entry is null)
        {
            return new PrintResult(false, "perr.notFound", printerId);
        }

        byte[] job;
        try
        {
            job = QlRasterEncoder.Encode(image, media, options);
        }
        catch (ArgumentException ex)
        {
            return new PrintResult(false, "perr.layout", ex.Message);
        }

        await entry.Lock.WaitAsync(cancellationToken);
        Update(entry, entry.Info with { State = PrinterState.Printing, Updated = DateTimeOffset.Now });
        try
        {
            var (result, state) = await Task.Run(() => SendJob(entry, job, image, media, options, ignoreMediaMismatch), cancellationToken);
            Update(entry, state);
            return result;
        }
        catch
        {
            Update(entry, entry.Info with { State = PrinterState.Error, Updated = DateTimeOffset.Now });
            throw;
        }
        finally
        {
            entry.Lock.Release();
        }
    }

    private (PrintResult Result, PrinterInfo State) SendJob(Entry entry, byte[] job, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch)
    {
        try
        {
            using var connection = UsbPrinterConnection.Open(_context, entry.Usb);
            if (connection is null)
            {
                return (new PrintResult(false, "perr.notFound"), Offline(entry, "notFound", null));
            }

            var status = connection.RequestStatus();
            var state = FromStatus(entry, status, busy: false);

            if (!status.HasMedia)
            {
                return (new PrintResult(false, "perr.noMedia"), state);
            }

            if (status.HasError)
            {
                return (new PrintResult(false, "perr.printerError", string.Join(", ", status.Errors)), state);
            }

            if (!ignoreMediaMismatch && !media.Matches(status))
            {
                return (new PrintResult(false, "perr.mediaMismatch", LabelMedia.FromStatus(status)?.Name ?? $"{status.MediaWidthMm} mm"), state);
            }

            _logger.LogInformation("Printing {Copies} × {Media} on {Printer} ({Rows} rows, {Bytes} bytes)", options.Copies, media.Id, entry.Info.Name, image.Height, job.Length);
            var lengthMm = image.Height / LabelMedia.DotsPerMm;
            var timeout = TimeSpan.FromSeconds(10 + options.Copies * (3 + lengthMm / 40));
            var watch = Stopwatch.StartNew();
            var progress = RunJob(connection, entry, job, options.Copies, timeout, watch);

            if (progress.Last is { } last)
            {
                state = FromStatus(entry, last, busy: false);
            }

            if (progress.Error is { } error)
            {
                _logger.LogWarning("{Printer} reported an error after {Completed} of {Copies} labels: {Type}, errors {Errors}", entry.Info.Name, progress.Completed, options.Copies, error.Type, string.Join(", ", error.Errors));
                return (new PrintResult(false, "perr.printerError", string.Join(", ", error.Errors)), state);
            }

            var completed = progress.Finished ? options.Copies : progress.Completed;
            _logger.LogInformation("Printed {Completed} of {Copies} on {Printer} in {Seconds:0.0} s", progress.Completed, options.Copies, entry.Info.Name, watch.Elapsed.TotalSeconds);
            if (!progress.Finished)
            {
                // The job did not report its end: ask the printer for its current state instead of guessing.
                _logger.LogInformation("No end of job reported after {Seconds:0} s; querying status", watch.Elapsed.TotalSeconds);
                try
                {
                    state = FromStatus(entry, connection.RequestStatus(), busy: false);
                }
                catch (PrinterException ex)
                {
                    _logger.LogDebug("Status after print failed: {Message}", ex.Message);
                }
            }

            state = state with { State = state.Errors.Count > 0 ? PrinterState.Error : state.State == PrinterState.Printing ? PrinterState.Ready : state.State };
            return completed >= options.Copies
                ? (new PrintResult(true, "print.done"), state)
                : (new PrintResult(true, "print.sent"), state);
        }
        catch (PrinterException ex)
        {
            _logger.LogWarning("Print on {Printer} failed: {Message}", entry.Info.Id, ex.Message);
            return (new PrintResult(false, "perr." + ex.Key, ex.Message), Offline(entry, ex.Key, ex.Message));
        }
    }

    /// <summary>
    /// Sends the job and follows its status messages. The printer only accepts data as fast as it
    /// prints, so sending takes most of the job's time. A second thread reads the status channel
    /// meanwhile; unread messages for earlier labels would otherwise be lost.
    /// </summary>
    private static readonly TimeSpan IdleQuietTime = TimeSpan.FromSeconds(1.5);

    private JobProgress RunJob(UsbPrinterConnection connection, Entry entry, byte[] job, int copies, TimeSpan timeout, Stopwatch watch)
    {
        var progress = new JobProgress(copies);
        using var updates = new BlockingCollection<PrinterStatus>();
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    if (connection.ReadStatus(200) is { } update)
                    {
                        updates.Add(update);
                    }
                }
            }
            finally
            {
                updates.CompleteAdding();
            }
        });

        void Take(PrinterStatus update)
        {
            _logger.LogDebug("Status from {Printer}: {Type}, phase {Phase}", entry.Info.Id, update.Type, update.Phase);
            progress.Add(update);
        }

        void StopReader()
        {
            stop.Cancel();
            try
            {
                reader.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException ex) when (ex.InnerException is PrinterException)
            {
                _logger.LogDebug("Status reader stopped: {Message}", ex.InnerException.Message);
            }

            while (updates.TryTake(out var update))
            {
                Take(update);
            }
        }

        try
        {
            // One uninterrupted transfer: the printer pauses it while it prints, and cancelling a
            // paused write on a timeout can lose data (seen on the Raspberry Pi 3 USB controller).
            try
            {
                connection.Write(job, (int)Math.Max(1000, (timeout - watch.Elapsed).TotalMilliseconds));
                progress.AllSent = true;
            }
            catch (PrinterException)
            {
                // A printer error stops the transfer; report the printer's error instead of the timeout.
                StopReader();
                if (progress.Error is null)
                {
                    throw;
                }

                return progress;
            }

            // An idle printer only ends the job if it stays idle: it also pauses between labels.
            while (progress.Error is null && progress.Completed < copies && watch.Elapsed < timeout && !updates.IsCompleted)
            {
                if (updates.TryTake(out var update, progress.Idle ? IdleQuietTime : TimeSpan.FromMilliseconds(200)))
                {
                    Take(update);
                }
                else if (progress.Idle)
                {
                    break;
                }
            }
        }
        finally
        {
            StopReader();
        }

        return progress;
    }

    private static PrinterInfo FromStatus(Entry entry, PrinterStatus status, bool busy)
    {
        var media = LabelMedia.FromStatus(status);
        var state = busy ? PrinterState.Printing
            : status.HasError ? PrinterState.Error
            : !status.HasMedia ? PrinterState.NoMedia
            : PrinterState.Ready;
        return entry.Info with
        {
            Model = status.ModelName,
            State = state,
            MediaId = media?.Id,
            MediaName = media?.Name ?? (status.HasMedia ? $"{status.MediaWidthMm} mm" : null),
            MediaWidthMm = status.MediaWidthMm,
            MediaLengthMm = status.MediaLengthMm,
            Errors = status.Errors,
            ErrorKey = null,
            ErrorDetail = null,
            Updated = DateTimeOffset.Now,
        };
    }

    private static PrinterInfo Offline(Entry entry, string errorKey, string? detail) => entry.Info with
    {
        State = PrinterState.Offline,
        Errors = [],
        ErrorKey = errorKey,
        ErrorDetail = detail,
        Updated = DateTimeOffset.Now,
    };

    private void Update(Entry entry, PrinterInfo info)
    {
        bool changed;
        lock (_stateLock)
        {
            // Errors is a list (reference equality in records), so compare it separately.
            changed = entry.Info with { Updated = default, Errors = Array.Empty<string>() } != info with { Updated = default, Errors = Array.Empty<string>() }
                || !entry.Info.Errors.SequenceEqual(info.Errors);
            entry.Info = info;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        if (_context != IntPtr.Zero)
        {
            LibUsb.libusb_exit(_context);
            _context = IntPtr.Zero;
        }
    }

    private sealed class Entry(UsbPrinterInfo usb, PrinterInfo info)
    {
        public UsbPrinterInfo Usb { get; set; } = usb;

        public PrinterInfo Info { get; set; } = info;

        public SemaphoreSlim Lock { get; } = new(1, 1);
    }
}
