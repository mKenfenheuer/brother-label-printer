using System.Text.Json;
using LabelPrinter.Api;
using LabelPrinter.Printing;
using Microsoft.Extensions.Options;

namespace LabelPrinter.Printers;

public sealed class PrintersOptions
{
    /// <summary>Print servers from configuration (read-only in the UI).</summary>
    public List<ServerConnection> Servers { get; set; } = [];

    /// <summary>Folder for servers.json (servers added in the UI).</summary>
    public string DataDir { get; set; } = "data";

    /// <summary>Seconds between status queries of remote servers while a browser is open.</summary>
    public int PollSeconds { get; set; } = 5;
}

/// <summary>A printer together with the backend it belongs to.</summary>
public sealed record PrinterEntry(string BackendKey, string BackendName, bool IsLocal, PrinterInfo Info)
{
    public string Key => $"{BackendKey}/{Info.Id}";

    public string DisplayName => IsLocal ? Info.Name : $"{Info.Name} ({BackendName})";
}

/// <summary>Servers added in the UI, stored as JSON.</summary>
public sealed class ServerStore
{
    private readonly string _file;
    private readonly Lock _lock = new();

    public ServerStore(IOptions<PrintersOptions> options, IWebHostEnvironment env)
    {
        var dir = Path.GetFullPath(Path.Combine(env.ContentRootPath, options.Value.DataDir));
        Directory.CreateDirectory(dir);
        _file = Path.Combine(dir, "servers.json");
    }

    public List<ServerConnection> Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_file))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<ServerConnection>>(File.ReadAllText(_file), LabelPrinter.Model.LabelDocument.FileJson) ?? [];
        }
    }

    public void Save(List<ServerConnection> servers)
    {
        lock (_lock)
        {
            File.WriteAllText(_file, JsonSerializer.Serialize(servers.Where(s => s.Source == ServerSource.User).ToList(), LabelPrinter.Model.LabelDocument.FileJson));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }
}

/// <summary>
/// All printers the designer can use: local USB printers plus every connected print server.
/// Remote servers are polled only while a browser is open.
/// </summary>
public sealed class PrinterRegistry : BackgroundService
{
    private readonly PrintersOptions _options;
    private readonly ServerStore _store;
    private readonly LocalPrinterBackend _local;
    private readonly ILogger<PrinterRegistry> _logger;
    private readonly Lock _lock = new();
    private List<ServerConnection> _userServers;
    private List<ServerConnection> _homeAssistantServers = [];
    private Dictionary<string, RemotePrinterBackend> _remotes = [];
    private int _watchers;

    public PrinterRegistry(IOptions<PrintersOptions> options, ServerStore store, UsbPrinterManager usb, ServerIdentity identity, ILogger<PrinterRegistry> logger)
    {
        _options = options.Value;
        _store = store;
        _logger = logger;
        _local = new LocalPrinterBackend(usb, identity);
        _userServers = store.Load();
        usb.Changed += RaiseChanged;
        Rebuild();
    }

    public event Action? Changed;

    public IReadOnlyList<IPrinterBackend> Backends
    {
        get
        {
            lock (_lock)
            {
                var list = new List<IPrinterBackend>();
                if (_local.Error != "disabled")
                {
                    list.Add(_local);
                }

                // A Home Assistant entry may point back at this app (USB add-on); show it only once.
                list.AddRange(_remotes.Values.Where(r => r.ServerId is null || r.ServerId != _local.ServerId));
                return list;
            }
        }
    }

    public IReadOnlyList<PrinterEntry> Printers
        => Backends.SelectMany(b => b.Printers.Select(p => new PrinterEntry(b.Key, b.Name, b.IsLocal, p))).ToList();

    public PrinterEntry? Find(string? key) => key is null ? null : Printers.FirstOrDefault(p => p.Key == key);

    /// <summary>The printer to preselect: ready first, then online, then any.</summary>
    public PrinterEntry? Default()
    {
        var printers = Printers;
        return printers.FirstOrDefault(p => p.Info.CanPrint)
            ?? printers.FirstOrDefault(p => p.Info.Online)
            ?? printers.FirstOrDefault();
    }

    public IReadOnlyList<ServerConnection> Servers
    {
        get
        {
            lock (_lock)
            {
                return _remotes.Values.Select(r => r.Connection!).ToList();
            }
        }
    }

    public IDisposable Watch()
    {
        if (Interlocked.Increment(ref _watchers) == 1)
        {
            _ = RefreshAsync();
        }

        return new Subscription(() => Interlocked.Decrement(ref _watchers));
    }

    public void AddServer(ServerConnection connection)
    {
        connection.Source = ServerSource.User;
        lock (_lock)
        {
            _userServers.Add(connection);
            _store.Save(_userServers);
            Rebuild();
        }

        _ = RefreshAsync();
    }

    public void RemoveServer(string id)
    {
        lock (_lock)
        {
            _userServers.RemoveAll(s => s.Id == id);
            _store.Save(_userServers);
            Rebuild();
        }

        RaiseChanged();
    }

    /// <summary>Called by the Home Assistant link with the servers configured in the integration.</summary>
    public void SetHomeAssistantServers(List<ServerConnection> servers)
    {
        lock (_lock)
        {
            var before = string.Join('|', _homeAssistantServers.Select(s => $"{s.Id}:{s.Url}:{s.Token}"));
            var after = string.Join('|', servers.Select(s => $"{s.Id}:{s.Url}:{s.Token}"));
            if (before == after)
            {
                return;
            }

            _homeAssistantServers = servers;
            Rebuild();
        }

        _ = RefreshAsync();
    }

    private void Rebuild()
    {
        var wanted = _options.Servers.Select(s => { s.Source = ServerSource.Config; return s; })
            .Concat(_userServers)
            .Concat(_homeAssistantServers)
            .Where(s => !string.IsNullOrWhiteSpace(s.Url))
            .ToList();

        var next = new Dictionary<string, RemotePrinterBackend>();
        foreach (var connection in wanted)
        {
            var key = "srv-" + connection.Id;
            if (_remotes.TryGetValue(key, out var existing)
                && existing.Connection!.Url == connection.Url
                && existing.Connection.Token == connection.Token)
            {
                existing.Connection.Name = connection.Name;
                next[key] = existing;
            }
            else
            {
                next[key] = new RemotePrinterBackend(connection);
            }
        }

        foreach (var old in _remotes.Where(kv => !next.ContainsKey(kv.Key)))
        {
            old.Value.Dispose();
        }

        _remotes = next;
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        List<RemotePrinterBackend> remotes;
        lock (_lock)
        {
            remotes = _remotes.Values.ToList();
        }

        await Task.WhenAll(remotes.Select(r => r.RefreshAsync(cancellationToken)));
        RaiseChanged();
    }

    public Task RefreshAllAsync() => Task.WhenAll(_local.RefreshAsync(CancellationToken.None), RefreshAsync());

    public async Task<PrintResult> PrintAsync(string printerKey, MonoBitmap image, LabelMedia media, PrintJobOptions options, bool ignoreMediaMismatch)
    {
        var separator = printerKey.IndexOf('/');
        var backendKey = separator < 0 ? printerKey : printerKey[..separator];
        var printerId = separator < 0 ? string.Empty : printerKey[(separator + 1)..];
        var backend = Backends.FirstOrDefault(b => b.Key == backendKey);
        if (backend is null)
        {
            return new PrintResult(false, "perr.noPrinter");
        }

        var result = await backend.PrintAsync(printerId, image, media, options, ignoreMediaMismatch, CancellationToken.None);
        if (!backend.IsLocal)
        {
            await backend.RefreshAsync(CancellationToken.None);
            RaiseChanged();
        }

        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(2, _options.PollSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (Volatile.Read(ref _watchers) == 0)
            {
                continue;
            }

            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Refreshing print servers failed");
            }
        }
    }

    private void RaiseChanged() => Changed?.Invoke();

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
