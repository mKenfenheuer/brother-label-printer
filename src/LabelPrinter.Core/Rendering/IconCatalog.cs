using System.Collections.Concurrent;
using System.Text.Json;
using SkiaSharp;
using Svg.Skia;

namespace LabelPrinter.Rendering;

public sealed record IconGroup(string Key, IReadOnlyList<string> Icons);

/// <summary>
/// Lucide icon set (ISC license), stored as SVG files under Assets/icons. Search works on the
/// English icon names and tags plus German keywords for the icons that matter for storage boxes.
/// </summary>
public sealed class IconCatalog
{
    /// <summary>Curated icons with German search words, grouped for the picker.</summary>
    private static readonly (string Group, (string Icon, string Words)[] Icons)[] Curated =
    [
        ("clothing", [
            ("shirt", "kleidung t-shirt hemd shirt textilien klamotten wäsche"),
            ("footprints", "schuhe stiefel"),
            ("glasses", "brille sonnenbrille"),
            ("gem", "schmuck ring"),
            ("crown", "krone kostüm prinzessin könig"),
            ("venetian-mask", "maske karneval fasching kostüm verkleidung"),
            ("drama", "theater masken kostüm karneval fasching verkleidung"),
            ("umbrella", "regenschirm regen"),
            ("backpack", "rucksack schule wandern"),
            ("luggage", "koffer reise urlaub"),
        ]),
        ("sports", [
            ("dumbbell", "sport fitness hantel training"),
            ("volleyball", "ball sport volleyball"),
            ("trophy", "pokal sieger"),
            ("medal", "medaille"),
            ("bike", "fahrrad rad radsport"),
            ("mountain-snow", "ski skifahren berge wintersport"),
            ("snowflake", "winter schnee ski"),
            ("waves", "schwimmen wasser strand"),
            ("sailboat", "segeln boot"),
            ("tent", "camping zelt outdoor"),
            ("fish", "angeln fisch"),
        ]),
        ("party", [
            ("party-popper", "party karneval fasching feier silvester"),
            ("tree-pine", "weihnachten tannenbaum weihnachtsdeko"),
            ("gift", "geschenk geschenkpapier weihnachten geburtstag"),
            ("cake", "geburtstag kuchen feier"),
            ("egg", "ostern ostereier"),
            ("rabbit", "ostern hase osterhase"),
            ("ghost", "halloween"),
            ("candy-cane", "weihnachten zuckerstange"),
            ("flame", "kerzen feuer"),
            ("sparkles", "deko dekoration glitzer"),
            ("star", "stern deko"),
        ]),
        ("kitchen", [
            ("utensils", "besteck geschirr küche"),
            ("cooking-pot", "topf töpfe kochen küche"),
            ("soup", "schüssel schüsseln geschirr suppe teller"),
            ("coffee", "tasse tassen kaffee geschirr"),
            ("wine", "gläser wein glas"),
            ("glass-water", "gläser glas wasser"),
            ("beer", "bier krug"),
            ("cookie", "plätzchen backen keks"),
            ("pizza", "essen"),
            ("milk", "milch flasche"),
        ]),
        ("home", [
            ("lamp", "lampe beleuchtung leuchte"),
            ("lightbulb", "glühbirne licht"),
            ("bed", "bettwäsche bett decken kissen"),
            ("sofa", "möbel kissen sofa"),
            ("bath", "bad handtücher badezimmer"),
            ("spray-can", "putzmittel reinigung"),
            ("droplets", "wasser putzen"),
            ("flower-2", "garten blumen pflanzen"),
            ("sprout", "pflanzen samen garten"),
            ("shovel", "garten schaufel gartengeräte"),
            ("home", "haus wohnung"),
            ("key", "schlüssel"),
        ]),
        ("kids", [
            ("baby", "baby babysachen kinder kinderkleidung"),
            ("toy-brick", "spielzeug lego bausteine"),
            ("puzzle", "puzzle spiele"),
            ("dices", "spiele brettspiele würfel"),
            ("gamepad-2", "spiele konsole videospiele"),
            ("palette", "malen farben basteln"),
            ("scissors", "basteln nähen schere"),
            ("spool", "nähen garn stoff"),
            ("sticker", "aufkleber sticker"),
            ("dog", "hund haustier"),
            ("cat", "katze haustier"),
        ]),
        ("media", [
            ("book", "bücher buch"),
            ("book-open", "bücher lesen"),
            ("files", "dokumente unterlagen papiere akten"),
            ("folder-archive", "ordner archiv akten unterlagen"),
            ("newspaper", "zeitschriften zeitungen"),
            ("image", "fotos bilder"),
            ("camera", "kamera foto"),
            ("music", "musik noten"),
            ("disc-3", "cds dvds schallplatten"),
            ("guitar", "gitarre instrument"),
            ("scroll", "urkunden"),
            ("mail", "briefe post"),
        ]),
        ("tech", [
            ("cable", "kabel ladekabel"),
            ("plug", "stecker strom elektro"),
            ("laptop", "laptop computer"),
            ("monitor", "bildschirm computer"),
            ("tv", "fernseher"),
            ("headphones", "kopfhörer"),
            ("wrench", "werkzeug schraubenschlüssel"),
            ("hammer", "werkzeug hammer"),
            ("drill", "bohrmaschine werkzeug"),
            ("tool-case", "werkzeugkasten werkzeug"),
            ("car", "auto zubehör"),
        ]),
        ("storage", [
            ("package", "paket karton kiste box"),
            ("box", "box kiste karton"),
            ("boxes", "kisten kartons umzug"),
            ("archive", "archiv aufbewahrung"),
            ("warehouse", "lager keller dachboden"),
            ("heart", "erinnerungen andenken liebe"),
            ("calendar", "kalender datum"),
            ("lock", "privat verschlossen"),
            ("pill", "medikamente apotheke"),
            ("shield-plus", "erste hilfe medizin"),
        ]),
    ];

    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "Assets", "icons");
    private readonly Dictionary<string, string> _searchText = [];
    private readonly ConcurrentDictionary<(string, double), SKPicture?> _pictures = new();

    public IconCatalog()
    {
        var tags = new Dictionary<string, string[]>();
        var tagFile = Path.Combine(_dir, "_tags.json");
        if (File.Exists(tagFile))
        {
            tags = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(tagFile)) ?? [];
        }

        var german = Curated.SelectMany(g => g.Icons).ToDictionary(i => i.Icon, i => i.Words);
        foreach (var file in Directory.EnumerateFiles(_dir, "*.svg"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var words = name.Replace('-', ' ');
            if (tags.TryGetValue(name, out var t))
            {
                words += " " + string.Join(' ', t);
            }

            if (german.TryGetValue(name, out var g))
            {
                words = g + " " + words;
            }

            _searchText[name] = words.ToLowerInvariant();
        }

        Groups = Curated
            .Select(g => new IconGroup(g.Group, g.Icons.Select(i => i.Icon).Where(Exists).ToList()))
            .ToList();
    }

    public IReadOnlyList<IconGroup> Groups { get; }

    public int Count => _searchText.Count;

    public bool Exists(string name) => _searchText.ContainsKey(name);

    public string? PathFor(string name) => Exists(name) ? Path.Combine(_dir, name + ".svg") : null;

    /// <summary>Icons whose name, tags or German keywords contain every search word. German matches rank first.</summary>
    public IReadOnlyList<string> Search(string query, int limit = 120)
    {
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var curated = Groups.SelectMany(g => g.Icons).ToHashSet();
        return _searchText
            .Where(kv => words.All(w => kv.Value.Contains(w)))
            .OrderByDescending(kv => curated.Contains(kv.Key))
            .ThenByDescending(kv => kv.Key.StartsWith(words[0]))
            .ThenBy(kv => kv.Key)
            .Select(kv => kv.Key)
            .Take(limit)
            .ToList();
    }

    /// <summary>The icon as a Skia picture (24×24 units), black strokes.</summary>
    public SKPicture? GetPicture(string name, double strokeWidth)
    {
        return _pictures.GetOrAdd((name, Math.Round(strokeWidth, 2)), key =>
        {
            var path = PathFor(key.Item1);
            if (path is null)
            {
                return null;
            }

            var svgText = File.ReadAllText(path)
                .Replace("currentColor", "#000000")
                .Replace("stroke-width=\"2\"", $"stroke-width=\"{key.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"");
            var svg = new SKSvg();
            return svg.FromSvg(svgText);
        });
    }
}
