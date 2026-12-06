using LabelPrinter.Api;

// Headless print server: exposes the Brother QL printers on this machine's USB bus over HTTP.
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.ApplyDataDir();
builder.Services.AddPrintServer(builder.Configuration);

var app = builder.Build();
app.MapGet("/", (ServerIdentity identity) => Results.Text(
    $"Label print server \"{identity.Name}\" {ServerIdentity.Version}. API: {PrintServerApi.Prefix} (Authorization: Bearer <token>)"));
app.MapPrintServerApi();
app.Run();
