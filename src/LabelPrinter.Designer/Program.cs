using LabelPrinter.Api;
using LabelPrinter.Components;
using LabelPrinter.Localization;
using LabelPrinter.Printers;
using LabelPrinter.Rendering;
using LabelPrinter.Services;
using LabelPrinter.Storage;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.ApplyDataDir();
HomeAssistantLink.AddAddonOptions(builder.Configuration);

// Keys for antiforgery tokens live next to the labels, so they survive restarts and container updates.
var dataDir = Path.GetFullPath(builder.Configuration["Storage:DataDir"] ?? "data", builder.Environment.ContentRootPath);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// The designer hosts the print server API for the USB printers on this machine (Usb:Enabled).
builder.Services.AddPrintServer(builder.Configuration);
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.Configure<PrintersOptions>(builder.Configuration.GetSection("Printers"));

builder.Services.AddSingleton<LabelStore>();
builder.Services.AddSingleton<ThumbnailCache>();
builder.Services.AddSingleton<ServerStore>();
builder.Services.AddSingleton<PrinterRegistry>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PrinterRegistry>());
builder.Services.AddHostedService<HomeAssistantLink>();
builder.Services.AddSingleton<LabelPrintService>();
builder.Services.AddScoped<Loc>();
builder.Services.AddScoped<EditorSession>();

var app = builder.Build();

// Home Assistant ingress serves the add-on below /api/hassio_ingress/<token>/ and passes that prefix in a header.
var ingressOnly = HomeAssistantLink.IsAddon && builder.Configuration.GetValue("HomeAssistant:IngressOnly", true);
app.Use(async (context, next) =>
{
    var ingressPath = context.Request.Headers["X-Ingress-Path"].ToString();
    if (!string.IsNullOrEmpty(ingressPath) && ingressPath.StartsWith('/'))
    {
        context.Request.PathBase = ingressPath.TrimEnd('/');
    }

    // As an add-on, the UI is only reachable through ingress; the print server API needs its token anyway.
    if (ingressOnly && !context.Request.Path.StartsWithSegments(PrintServerApi.Prefix)
        && context.Connection.RemoteIpAddress?.ToString() is not ("172.30.32.2" or "::ffff:172.30.32.2"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.MapStaticAssets();

app.MapPrintServerApi();

// Icon files for the picker in the browser.
app.MapGet("/icons/{name}.svg", (string name, IconCatalog icons) =>
    icons.PathFor(name) is { } path ? Results.File(path, "image/svg+xml") : Results.NotFound());

// Language switch: stores the choice in a cookie and reloads the page.
app.MapGet("/language/{code}", (string code, string? returnUrl, HttpContext http) =>
{
    var basePath = http.Request.PathBase.Value ?? string.Empty;
    http.Response.Cookies.Append("lang", code == "en" ? "en" : "de", new CookieOptions
    {
        MaxAge = TimeSpan.FromDays(365),
        IsEssential = true,
        Path = string.IsNullOrEmpty(basePath) ? "/" : basePath,
    });
    var target = string.IsNullOrEmpty(returnUrl) || returnUrl.Contains("//") || returnUrl.Contains(':') ? string.Empty : returnUrl.TrimStart('/');
    return Results.Redirect($"{basePath}/{target}");
});

// Saved labels, e.g. for scripts.
app.MapGet("/labels.json", (LabelStore store) =>
    store.All().Select(d => new { d.Id, d.Fields.Number, d.Fields.Title, d.Fields.Contents, d.Fields.Location, d.MediaId, d.Modified }));

app.MapGet("/labels/{id}.png", (string id, LabelStore store, LabelRenderer renderer) =>
    store.Get(id) is { } doc ? Results.File(LabelRenderer.ToPng(renderer.Render(doc)), "image/png") : Results.NotFound());

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
