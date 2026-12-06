using System.Text.Json;
using System.Text.Json.Serialization;

namespace LabelPrinter.Storage;

using LabelPrinter.Model;

public sealed class StorageOptions
{
    /// <summary>Directory for saved labels. Relative paths are resolved against the app's content root.</summary>
    public string DataDir { get; set; } = "data";
}

/// <summary>Saves each label as one JSON file. Small, human-readable and easy to back up.</summary>
public sealed class LabelStore
{
    public static JsonSerializerOptions JsonOptions => LabelDocument.FileJson;

    private readonly string _dir;
    private readonly Lock _lock = new();
    private Dictionary<string, LabelDocument>? _cache;

    public LabelStore(Microsoft.Extensions.Options.IOptions<StorageOptions> options, IWebHostEnvironment env)
    {
        var dir = options.Value.DataDir;
        if (dir.StartsWith('~'))
        {
            dir = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir[1..].TrimStart('/'));
        }

        _dir = Path.GetFullPath(Path.Combine(env.ContentRootPath, dir, "labels"));
        Directory.CreateDirectory(_dir);
    }

    public string DirectoryPath => _dir;

    public event Action? Changed;

    public IReadOnlyList<LabelDocument> All()
    {
        lock (_lock)
        {
            return Load().Values.OrderByDescending(d => d.Modified).Select(d => d.Clone()).ToList();
        }
    }

    public LabelDocument? Get(string id)
    {
        lock (_lock)
        {
            return Load().TryGetValue(id, out var doc) ? doc.Clone() : null;
        }
    }

    public bool Exists(string id)
    {
        lock (_lock)
        {
            return Load().ContainsKey(id);
        }
    }

    public void Save(LabelDocument document)
    {
        lock (_lock)
        {
            document.Modified = DateTimeOffset.Now;
            var copy = document.Clone();
            var path = PathFor(copy.Id);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(copy, JsonOptions));
            File.Move(temp, path, overwrite: true);
            Load()[copy.Id] = copy;
        }

        Changed?.Invoke();
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            File.Delete(PathFor(id));
            Load().Remove(id);
        }

        Changed?.Invoke();
    }

    /// <summary>Next free box number: highest numeric number + 1.</summary>
    public string NextNumber()
    {
        lock (_lock)
        {
            var max = Load().Values
                .Select(d => int.TryParse(new string(d.Fields.Number.Where(char.IsDigit).ToArray()), out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();
            return (max + 1).ToString();
        }
    }

    private string PathFor(string id)
    {
        if (id.Length == 0 || id.Any(c => !char.IsAsciiLetterOrDigit(c)))
        {
            throw new ArgumentException("Invalid label id.", nameof(id));
        }

        return Path.Combine(_dir, id + ".json");
    }

    private Dictionary<string, LabelDocument> Load()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        _cache = [];
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            try
            {
                var doc = JsonSerializer.Deserialize<LabelDocument>(File.ReadAllText(file), JsonOptions);
                if (doc is not null)
                {
                    _cache[doc.Id] = doc;
                }
            }
            catch (JsonException)
            {
                // Skip damaged files instead of failing the whole library.
            }
        }

        return _cache;
    }
}
