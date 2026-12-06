using Microsoft.Extensions.Configuration;

namespace LabelPrinter.Api;

public static class HostSettings
{
    private static readonly string[] DataSections = ["Storage", "PrintServer", "Printers"];

    /// <summary>
    /// A top-level <c>DataDir</c> (e.g. environment variable <c>DataDir=/var/lib/labelprinter</c>) sets the
    /// data folder of every module at once.
    /// </summary>
    public static IConfigurationManager ApplyDataDir(this IConfigurationManager configuration)
    {
        if (configuration["DataDir"] is { Length: > 0 } dir)
        {
            configuration.AddInMemoryCollection(DataSections.Select(s => KeyValuePair.Create($"{s}:DataDir", (string?)dir)));
        }

        return configuration;
    }
}
