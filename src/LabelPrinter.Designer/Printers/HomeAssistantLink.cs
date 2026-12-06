using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LabelPrinter.Api;

namespace LabelPrinter.Printers;

/// <summary>
/// Active only when the designer runs as a Home Assistant add-on (SUPERVISOR_TOKEN is set):
/// announces the add-on's USB printers to the integration via Supervisor discovery and loads the
/// print servers that are configured in the integration.
/// </summary>
public sealed class HomeAssistantLink(
    PrinterRegistry registry,
    ServerIdentity identity,
    IConfiguration configuration,
    ILogger<HomeAssistantLink> logger) : BackgroundService
{
    public const string Domain = "brother_label";

    private static readonly string? SupervisorToken = Environment.GetEnvironmentVariable("SUPERVISOR_TOKEN");

    public static bool IsAddon => !string.IsNullOrEmpty(SupervisorToken);

    /// <summary>
    /// Maps the add-on options (<c>/data/options.json</c>, written by the Supervisor) to configuration keys:
    /// <c>name</c> → PrintServer:Name, <c>token</c> → PrintServer:Token (empty keeps the generated token).
    /// </summary>
    public static void AddAddonOptions(IConfigurationManager configuration, string path = "/data/options.json")
    {
        if (!IsAddon || !File.Exists(path))
        {
            return;
        }

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var values = new Dictionary<string, string?>();
        if (json.RootElement.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n)
        {
            values["PrintServer:Name"] = n;
        }

        if (json.RootElement.TryGetProperty("token", out var token) && token.GetString() is { Length: > 0 } t)
        {
            values["PrintServer:Token"] = t;
        }

        configuration.AddInMemoryCollection(values);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsAddon)
        {
            return;
        }

        using var http = new HttpClient { BaseAddress = new Uri("http://supervisor/"), Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SupervisorToken);

        // The add-on may start before Home Assistant Core: repeat the announcement until it is accepted.
        var announced = false;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            announced = announced || await AnnounceAsync(http, stoppingToken);
            await LoadServersAsync(http, stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Tells Home Assistant how to reach this add-on's print server API.</summary>
    private async Task<bool> AnnounceAsync(HttpClient http, CancellationToken cancellationToken)
    {
        var port = configuration.GetValue("HomeAssistant:Port", 5080);
        var body = new
        {
            service = Domain,
            config = new
            {
                host = System.Net.Dns.GetHostName(),
                port,
                token = identity.Token,
                server_id = identity.ServerId,
                name = identity.Name,
            },
        };

        try
        {
            using var response = await http.PostAsJsonAsync("discovery", body, cancellationToken);
            logger.LogInformation("Supervisor discovery for {Domain}: HTTP {Status}", Domain, (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Supervisor discovery failed: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>Reads the print servers configured in the integration (GET /api/brother_label/servers).</summary>
    private async Task LoadServersAsync(HttpClient http, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync($"core/api/{Domain}/servers", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // 404: the integration is not installed yet. The designer still works with local USB printers.
                registry.SetHomeAssistantServers([]);
                return;
            }

            var servers = await response.Content.ReadFromJsonAsync<List<HaServer>>(cancellationToken) ?? [];
            registry.SetHomeAssistantServers(servers
                .Where(s => s.ServerId != identity.ServerId)
                .Select(s => new ServerConnection { Id = "ha" + s.EntryId, Name = s.Name, Url = s.Url, Token = s.Token, Source = ServerSource.HomeAssistant })
                .ToList());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                logger.LogDebug("Loading servers from Home Assistant failed: {Message}", ex.Message);
            }
        }
    }

    private sealed record HaServer(
        [property: JsonPropertyName("entry_id")] string EntryId,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("server_id")] string? ServerId);
}
