using SkiaSharp;

namespace LabelPrinter.Rendering;

public sealed record FontFamilyInfo(string Key, string Name, string RegularFile, string? BoldFile);

/// <summary>Bundled fonts (SIL Open Font License). The renderer never depends on system fonts.</summary>
public sealed class FontCatalog : IDisposable
{
    public static readonly IReadOnlyList<FontFamilyInfo> Families =
    [
        new("inter", "Inter", "inter-400.ttf", "inter-700.ttf"),
        new("inter-black", "Inter Black", "inter-900.ttf", null),
        new("roboto-condensed", "Roboto Condensed", "roboto-condensed-400.ttf", "roboto-condensed-700.ttf"),
        new("oswald", "Oswald", "oswald-400.ttf", "oswald-700.ttf"),
        new("bebas", "Bebas Neue", "bebas-neue-400.ttf", null),
        new("roboto-slab", "Roboto Slab", "roboto-slab-400.ttf", "roboto-slab-700.ttf"),
        new("marker", "Permanent Marker", "permanent-marker-400.ttf", null),
    ];

    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "Assets", "fonts");
    private readonly Dictionary<string, SKTypeface> _cache = [];
    private readonly Lock _lock = new();

    public SKTypeface Get(string key, bool bold)
    {
        var family = Families.FirstOrDefault(f => f.Key == key) ?? Families[0];
        var file = bold && family.BoldFile is not null ? family.BoldFile : family.RegularFile;
        lock (_lock)
        {
            if (!_cache.TryGetValue(file, out var typeface))
            {
                typeface = SKTypeface.FromFile(Path.Combine(_dir, file)) ?? SKTypeface.Default;
                _cache[file] = typeface;
            }

            return typeface;
        }
    }

    public void Dispose()
    {
        foreach (var typeface in _cache.Values)
        {
            typeface.Dispose();
        }
    }
}
