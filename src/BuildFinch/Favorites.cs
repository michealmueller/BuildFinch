using System.Text.Json;

namespace BuildFinch;

// Per-user, per-project storage. Never cache signed URLs or build metadata.
sealed class Favorites(string? folder = null)
{
    readonly string root = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildFinch", "favorites");

    string FileFor(string projectPath) => Path.Combine(root,
        Uri.EscapeDataString(projectPath) + ".json");

    public HashSet<string> Read(string projectPath)
    {
        var file = FileFor(projectPath);
        if (PrivateSession.Enabled) return PrivateSession.Read(file) is { } data ?
            JsonSerializer.Deserialize<HashSet<string>>(data) ?? [] : [];
        if (!File.Exists(file)) return [];
        return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(file)) ?? [];
    }

    public HashSet<string> Set(string projectPath, string id, bool favorite)
    {
        var ids = Read(projectPath);
        if (favorite) ids.Add(id);
        else ids.Remove(id);
        if (PrivateSession.Enabled)
        {
            PrivateSession.Write(FileFor(projectPath), JsonSerializer.Serialize(ids));
            return ids;
        }
        Directory.CreateDirectory(root);
        var file = FileFor(projectPath);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(ids));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
        return ids;
    }
}
