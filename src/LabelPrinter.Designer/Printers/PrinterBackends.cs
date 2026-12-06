using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LabelPrinter.Api;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;

namespace LabelPrinter.Printers;

public enum ServerSource
{
    /// <summary>appsettings.json / environment.</summary>
    Config,

    /// <summary>Added on the printers page.</summary>
    User,

    /// <summary>Configured in the Home Assistant integration.</summary>
    HomeAssistant,
}

/// <summary>Connection to a remote print server.</summary>
public sealed class ServerConnection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    public ServerSource Source { get; set; } = ServerSource.User;
}

/// <summary>A source of printers: the local USB bus or a remote print server.</summary>
public interface IPrinterBackend
{
    string Key { get; }

    string Name { get; }

    bool IsLocal { get; }

    ServerConnection? Connection { get; }

    /// <summary>Server id reported by the backend (used to skip a server that is this very app).</summary>
    string? ServerId { get; }

    IReadOnlyList<PrinterInfo> Printers { get; }

    /// <summary>Localization key or message when the backend itself is unreachable.</summary>
    string? Error { get; }

    Task RefreshAsync(CancellationToken cancellationToken);

    Task<PrintResult> PrintAsync(string printerId, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch, CancellationToken cancellationToken);
}

public sealed class LocalPrinterBackend(UsbPrinterManager usb, ServerIdentity identity) : IPrinterBackend
{
    public string Key => "local";

    public string Name => identity.Name;

    public bool IsLocal => true;

    public ServerConnection? Connection => null;

    public string? ServerId => identity.ServerId;

    public IReadOnlyList<PrinterInfo> Printers => usb.Printers;

    public string? Error => usb.UsbError;

    public Task RefreshAsync(CancellationToken cancellationToken) => usb.RefreshAsync(cancellationToken);

    public Task<PrintResult> PrintAsync(string printerId, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch, CancellationToken cancellationToken)
        => usb.PrintAsync(printerId, image, media, options, ignoreMediaMismatch, cancellationToken);
}

/// <summary>Talks to a print server over its REST API. The designer renders, the server only prints.</summary>
public sealed class RemotePrinterBackend : IPrinterBackend, IDisposable
{
    private readonly HttpClient _http;
    private ServerInfo? _info;

    public RemotePrinterBackend(ServerConnection connection)
        : this(connection, null)
    {
    }

    /// <summary>Test hook: route requests through a custom handler (e.g. an in-memory test server).</summary>
    internal RemotePrinterBackend(ServerConnection connection, HttpMessageHandler? handler)
    {
        Connection = connection;
        _http = new HttpClient(handler ?? new HttpClientHandler())
        {
            BaseAddress = new Uri(connection.Url.TrimEnd('/') + "/"),
            // Limits are set per request: status queries are short, a print takes as long as the job.
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", connection.Token);
    }

    private static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The server answers a print request when the printer has finished the job, so the limit grows
    /// with the number and length of the labels. It stays well above the server's own job limit.
    /// </summary>
    internal static TimeSpan PrintTimeout(MonoBitmap image, int copies)
    {
        var lengthMm = image.Height / LabelMedia.DotsPerMm;
        return TimeSpan.FromSeconds(30 + Math.Max(1, copies) * (5 + lengthMm / 20));
    }

    public string Key => "srv-" + Connection!.Id;

    public string Name => string.IsNullOrWhiteSpace(Connection!.Name) ? _info?.Name ?? Connection.Url : Connection.Name;

    public bool IsLocal => false;

    public ServerConnection? Connection { get; }

    public string? ServerId => _info?.ServerId;

    public IReadOnlyList<PrinterInfo> Printers { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(InfoTimeout);
            using var response = await _http.GetAsync("api/v1/info", cts.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                SetOffline("unauthorized");
                return;
            }

            response.EnsureSuccessStatusCode();
            _info = await response.Content.ReadFromJsonAsync<ServerInfo>(ApiJson.Options, cts.Token);
            Printers = _info?.Printers ?? [];
            Error = _info?.UsbError is null ? null : "libusb";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                SetOffline("unreachable");
            }
        }
    }

    private void SetOffline(string error)
    {
        Error = error;
        Printers = Printers.Select(p => p with { State = PrinterState.Offline, Errors = [] }).ToList();
    }

    public async Task<PrintResult> PrintAsync(string printerId, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch, CancellationToken cancellationToken)
    {
        var request = new PrintRequest
        {
            Image = Convert.ToBase64String(LabelRenderer.ToPng(image)),
            Media = media.Id,
            Copies = options.Copies,
            CutEach = options.CutEach,
            IgnoreMediaMismatch = ignoreMediaMismatch,
        };

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(PrintTimeout(image, options.Copies));
            using var response = await _http.PostAsJsonAsync($"api/v1/printers/{Uri.EscapeDataString(printerId)}/print", request, ApiJson.Options, cts.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new PrintResult(false, "perr.unauthorized", Name);
            }

            var result = await response.Content.ReadFromJsonAsync<PrintResult>(ApiJson.Options, cts.Token);
            return result ?? new PrintResult(false, "perr.server", $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new PrintResult(false, "perr.unreachable", $"{Name}: {ex.Message}");
        }
    }

    public void Dispose() => _http.Dispose();
}
