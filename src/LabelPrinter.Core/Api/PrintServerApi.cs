using LabelPrinter.Model;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LabelPrinter.Api;

/// <summary>
/// The print server: USB printers plus a token-protected REST API. The standalone print server and
/// the designer (when it drives local printers) host the same API.
/// </summary>
public static class PrintServerApi
{
    public const string Prefix = "/api/v1";

    /// <summary>Renderer, fonts and icons (needed by every module).</summary>
    public static IServiceCollection AddLabelRendering(this IServiceCollection services)
    {
        services.AddSingleton<FontCatalog>();
        services.AddSingleton<IconCatalog>();
        services.AddSingleton<LabelRenderer>();
        services.AddSingleton<LabelJobs>();
        return services;
    }

    public static IServiceCollection AddPrintServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLabelRendering();
        services.Configure<UsbOptions>(configuration.GetSection("Usb"));
        services.Configure<PrintServerOptions>(configuration.GetSection("PrintServer"));
        services.AddSingleton<ServerIdentity>();
        services.AddSingleton<UsbPrinterManager>();
        services.AddHostedService(sp => sp.GetRequiredService<UsbPrinterManager>());
        services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
        return services;
    }

    public static RouteGroupBuilder MapPrintServerApi(this IEndpointRouteBuilder app)
    {
        // Create the identity now so the token appears in the log at startup.
        app.ServiceProvider.GetRequiredService<ServerIdentity>();

        var api = app.MapGroup(Prefix).AddEndpointFilter(async (context, next) =>
        {
            var identity = context.HttpContext.RequestServices.GetRequiredService<ServerIdentity>();
            var header = context.HttpContext.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
            return identity.IsValid(token) ? await next(context) : Results.Unauthorized();
        });

        api.MapGet("/info", (ServerIdentity identity, UsbPrinterManager usb) =>
            new ServerInfo(identity.ServerId, identity.Name, ServerIdentity.Version, usb.Printers, usb.UsbError == "disabled" ? null : usb.UsbError));

        api.MapGet("/printers", (UsbPrinterManager usb) => usb.Printers);

        api.MapPost("/printers/refresh", async (UsbPrinterManager usb, CancellationToken ct) =>
        {
            await usb.RefreshAsync(ct);
            return usb.Printers;
        });

        api.MapGet("/printers/{id}", (string id, UsbPrinterManager usb) =>
            usb.Get(id) is { } printer ? Results.Ok(printer) : Results.NotFound());

        api.MapPost("/printers/{id}/print", async (string id, PrintRequest request, UsbPrinterManager usb, LabelJobs jobs, CancellationToken ct) =>
        {
            if (usb.Get(id) is not { } printer)
            {
                return Results.NotFound(new PrintResult(false, "perr.notFound", id));
            }

            MonoBitmap image;
            LabelMedia media;
            try
            {
                (image, media) = jobs.Build(request, printer.MediaId is null ? null : LabelMedia.Get(printer.MediaId));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new PrintResult(false, "perr.request", ex.Message));
            }

            var options = new PrintJobOptions(Copies: Math.Clamp(request.Copies, 1, 50), CutEach: request.CutEach);
            var result = await usb.PrintAsync(id, image, media, options, request.IgnoreMediaMismatch, ct);
            return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
        });

        api.MapGet("/media", () => LabelMedia.All.Select(m => new MediaInfo(m.Id, m.Name, m.Shape.ToString().ToLowerInvariant(), m.WidthMm, m.LengthMm)));

        api.MapGet("/templates", () => Templates.Keys);

        return api;
    }
}
