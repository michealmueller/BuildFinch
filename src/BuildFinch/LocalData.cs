using System.Text.Json;

namespace BuildFinch;

// Only persist stored fields. Derived properties (URLs, device eligibility and
// remaining time) are re-evaluated when the record is read.
sealed class LocalFile<T>(string folder, string name) where T : class
{
    readonly string file = Path.Combine(folder, name);
    static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };
    public string? Warning { get; private set; }

    public T? Read()
    {
        try
        {
            if (PrivateSession.UsesMemory(name))
                return PrivateSession.Read(file) is { } data ? JsonSerializer.Deserialize<T>(data, Options) : null;
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning = $"Could not read {name}.";
            return null;
        }
    }

    public bool Save(T? value, bool overwrite = true)
    {
        try
        {
            if (PrivateSession.UsesMemory(name))
                PrivateSession.Write(file, value == null ? null : JsonSerializer.Serialize(value, Options));
            else if (value == null)
            {
                if (Directory.Exists(folder)) File.Delete(file);
            }
            else
            {
                Directory.CreateDirectory(folder);
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
                    File.Move(temp, file, overwrite);
                }
                finally { File.Delete(temp); }
            }
            Warning = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = $"Could not update {name}. Check local storage.";
            return false;
        }
    }
}

record CachedCatalog(string Project, string Name, DateTimeOffset Updated, Build[] Builds);

sealed class CatalogCache(string folder)
{
    readonly LocalFile<CachedCatalog> file = new(folder, "catalog.json");
    public string? Warning => file.Warning;
    public bool Clear() => file.Save(null);

    public bool Save(string project, string name, DateTimeOffset updated, IEnumerable<Build> builds) =>
        file.Save(new(project, name, updated, builds.DistinctBy(b => b.Id).Take(100).Select(b => b with
        {
            PageUrl = b.ExpoPage?.AbsoluteUri, InitiatedBy = null, GitCommitMessage = null
        }).ToArray()));

    public CachedCatalog? Read(string project)
    {
        var data = file.Read();
        return data is { Name.Length: > 0, Builds.Length: <= 100 } && data.Project == project &&
            data.Updated != default && data.Builds.All(b => b is { Id.Length: > 0, Platform.Length: > 0, Status.Length: > 0 }
                && (b.PageUrl == null || b.ExpoPage != null)) ? data : null;
    }
}
