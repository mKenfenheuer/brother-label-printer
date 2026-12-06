using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LabelPrinter.Api;
using LabelPrinter.Model;
using LabelPrinter.Printers;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LabelPrinter.Tests;

/// <summary>Runs the print server API in memory with USB disabled, so no printer is touched.</summary>
public sealed class PrintServerApiTests : IAsyncLifetime
{
    private const string Token = "test-token-123";
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "lp-tests-" + Guid.NewGuid().ToString("N"));
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Usb:Enabled"] = "false";
        builder.Configuration["PrintServer:Token"] = Token;
        builder.Configuration["PrintServer:Name"] = "Test-Pi";
        builder.Configuration["PrintServer:DataDir"] = _dataDir;
        builder.Services.AddPrintServer(builder.Configuration);
        _app = builder.Build();
        _app.MapPrintServerApi();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_dataDir, recursive: true);
    }

    private HttpClient Client(string? token = Token)
    {
        var client = _app.GetTestClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    [Fact]
    public async Task RejectsMissingOrWrongToken()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(null).GetAsync("/api/v1/info")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("wrong").GetAsync("/api/v1/info")).StatusCode);
    }

    [Fact]
    public async Task ReportsServerInfo()
    {
        var info = await Client().GetFromJsonAsync<ServerInfo>("/api/v1/info", ApiJson.Options);
        Assert.Equal("Test-Pi", info!.Name);
        Assert.Empty(info.Printers);
        Assert.Null(info.UsbError);
        Assert.True(File.Exists(Path.Combine(_dataDir, "server.json")));
    }

    [Fact]
    public async Task ListsMediaAndTemplates()
    {
        var media = await Client().GetFromJsonAsync<List<MediaInfo>>("/api/v1/media", ApiJson.Options);
        Assert.Contains(media!, m => m.Id == "62" && m.Shape == "endless");
        var templates = await Client().GetFromJsonAsync<List<string>>("/api/v1/templates");
        Assert.Contains("classic", templates!);
    }

    [Fact]
    public async Task PrintToUnknownPrinterIsNotFound()
    {
        var response = await Client().PostAsJsonAsync("/api/v1/printers/nope/print", new PrintRequest { Label = new QuickLabel { Title = "x" } }, ApiJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PrintResult>(ApiJson.Options);
        Assert.Equal("perr.notFound", result!.MessageKey);
    }

    [Fact]
    public async Task RemoteBackendReadsServerAndPrintResults()
    {
        var connection = new ServerConnection { Url = "http://localhost", Token = Token };
        using var backend = new RemotePrinterBackend(connection, _app.GetTestServer().CreateHandler());
        await backend.RefreshAsync(CancellationToken.None);
        Assert.Null(backend.Error);
        Assert.Equal("Test-Pi", backend.Name);
        Assert.Equal(_app.Services.GetRequiredService<ServerIdentity>().ServerId, backend.ServerId);

        var media = LabelMedia.Get("62");
        var image = new MonoBitmap(media.PrintableWidthDots, 300);
        var result = await backend.PrintAsync("nope", image, media, new PrintJobOptions(), false, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal("perr.notFound", result.MessageKey);
    }

    [Fact]
    public async Task RemoteBackendReportsWrongToken()
    {
        var connection = new ServerConnection { Url = "http://localhost", Token = "wrong" };
        using var backend = new RemotePrinterBackend(connection, _app.GetTestServer().CreateHandler());
        await backend.RefreshAsync(CancellationToken.None);
        Assert.Equal("unauthorized", backend.Error);
    }

    [Fact]
    public void QuickLabelUsesLoadedRollAndIcon()
    {
        var jobs = _app.Services.GetRequiredService<LabelJobs>();
        var doc = jobs.BuildQuickLabel(new QuickLabel { Title = "Ski", Icon = "mdi:snowflake" }, null, LabelMedia.Get("62x100"));
        Assert.Equal("62x100", doc.MediaId);
        Assert.Equal(LabelOrientation.Landscape, doc.Orientation);
        Assert.Contains(doc.Elements, e => e.Kind == ElementKind.Icon && e.Icon == "snowflake");

        // Narrow rolls get the compact template; 62 × 29 turns to portrait.
        Assert.Equal("compact", jobs.BuildQuickLabel(new QuickLabel { Title = "Ski" }, null, LabelMedia.Get("29x90")).Template);
        Assert.Equal(LabelOrientation.Portrait, jobs.BuildQuickLabel(new QuickLabel { Title = "Ski" }, "62x29", null).Orientation);
    }

    [Fact]
    public void ImageJobsMustMatchTheRollWidth()
    {
        var jobs = _app.Services.GetRequiredService<LabelJobs>();
        var png = Convert.ToBase64String(LabelRenderer.ToPng(new MonoBitmap(100, 200)));
        var error = Assert.Throws<ArgumentException>(() => jobs.Build(new PrintRequest { Image = png, Media = "62" }, null));
        Assert.Contains("696", error.Message);

        var media = LabelMedia.Get("62");
        var image = new MonoBitmap(media.PrintableWidthDots, 200);
        image[5, 7] = true;
        var (decoded, decodedMedia) = jobs.Build(new PrintRequest { Image = Convert.ToBase64String(LabelRenderer.ToPng(image)), Media = "62" }, null);
        Assert.Equal("62", decodedMedia.Id);
        Assert.True(decoded[5, 7]);
        Assert.False(decoded[6, 7]);
    }
}
