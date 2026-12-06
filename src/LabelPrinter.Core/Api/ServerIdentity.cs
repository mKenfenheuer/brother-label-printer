using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LabelPrinter.Api;

public sealed class PrintServerOptions
{
    /// <summary>Name shown in clients, e.g. "Keller-Pi". Defaults to the host name.</summary>
    public string? Name { get; set; }

    /// <summary>API token. Empty: a random token is generated once and stored in <see cref="DataDir"/>.</summary>
    public string? Token { get; set; }

    /// <summary>Folder for server.json (id and generated token).</summary>
    public string DataDir { get; set; } = "data";
}

/// <summary>Stable server id, display name and API token of this print server.</summary>
public sealed class ServerIdentity
{
    public ServerIdentity(IOptions<PrintServerOptions> options, IWebHostEnvironment env, ILogger<ServerIdentity> logger)
    {
        var o = options.Value;
        var dir = Path.GetFullPath(Path.Combine(env.ContentRootPath, o.DataDir));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "server.json");

        Stored? stored = null;
        if (File.Exists(file))
        {
            stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(file));
        }

        if (stored is null || string.IsNullOrEmpty(stored.Id) || string.IsNullOrEmpty(stored.Token))
        {
            stored = new Stored(Guid.NewGuid().ToString("N")[..16], Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant());
            File.WriteAllText(file, JsonSerializer.Serialize(stored));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        ServerId = stored.Id;
        Name = string.IsNullOrWhiteSpace(o.Name) ? Environment.MachineName : o.Name;
        Token = string.IsNullOrWhiteSpace(o.Token) ? stored.Token : o.Token;
        logger.LogInformation("Print server \"{Name}\" (id {Id}). API token: {Token}", Name, ServerId, Token);
    }

    public string ServerId { get; }

    public string Name { get; }

    public string Token { get; }

    public static string Version => typeof(ServerIdentity).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Constant-time comparison of a presented token.</summary>
    public bool IsValid(string? presented)
    {
        if (string.IsNullOrEmpty(presented))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(Token));
    }

    private sealed record Stored(string Id, string Token);
}
