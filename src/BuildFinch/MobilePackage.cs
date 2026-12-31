using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace BuildFinch;

// Only read bounded metadata from the archive. No extraction, execution or resource fetching.
internal sealed partial class MobilePackage
{
    const int MetadataLimit = 4 * 1024 * 1024;
    internal Dictionary<string, string> Fields { get; } = [];
    readonly SortedSet<string> permissions = new(StringComparer.Ordinal);
    readonly SortedSet<string> architectures = new(StringComparer.Ordinal);

    internal static MobilePackage Inspect(Stream stream, string name, CancellationToken ct)
    {
        var kind = Path.GetExtension(name).ToLowerInvariant();
        if (kind is not (".apk" or ".aab" or ".ipa")) throw new InvalidDataException("Choose an APK, AAB or IPA.");
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 100_000) throw new InvalidDataException("Too many archive entries.");
        var result = new MobilePackage();
        result.Fields["Package type"] = kind[1..].ToUpperInvariant();
        if (kind == ".ipa") result.ReadApple(zip, ct);
        else result.ReadAndroid(zip, kind == ".aab", ct);
        if (result.architectures.Count > 0) result.Fields["Architectures"] = string.Join(", ", result.architectures);
        if (result.permissions.Count > 0)
            result.Fields[kind == ".ipa" ? "Privacy usage keys" : "Declared permissions"] = string.Join("\n", result.permissions);
        return result;
    }

    static byte[] ReadEntry(ZipArchiveEntry entry, CancellationToken ct, int limit = MetadataLimit)
    {
        if (entry.Length is 0 || entry.Length > limit) throw new InvalidDataException("Missing or oversized package metadata.");
        using var input = entry.Open();
        var data = new byte[entry.Length];
        for (int i = 0; i < data.Length; i += 65536)
        {
            ct.ThrowIfCancellationRequested();
            input.ReadExactly(data.AsSpan(i, Math.Min(65536, data.Length - i)));
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected metadata size.");
        return data;
    }

    static XElement Xml(byte[] bytes)
    {
        using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Ignore, MaxCharactersInDocument = MetadataLimit
        });
        return XElement.Load(reader);
    }

    void Add(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && value.Length <= 1024)
            Fields.TryAdd(label, value);
    }

    void ReadAndroid(ZipArchive zip, bool bundle, CancellationToken ct)
    {
        string path = bundle ? "base/manifest/AndroidManifest.xml" : "AndroidManifest.xml";
        var entries = zip.Entries.Where(e => e.FullName == path).Take(2).ToArray();
        if (entries.Length != 1) throw new InvalidDataException("Expected one Android manifest.");
        byte[] bytes = ReadEntry(entries[0], ct);
        if (bytes[0] == '<' || bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
        {
            var root = Xml(bytes);
            if (root.Name != "manifest") throw new InvalidDataException();
            foreach (var element in root.Elements().Prepend(root))
                AndroidElement(element.Name.LocalName, element.Attributes().Where(a => !a.IsNamespaceDeclaration)
                    .ToDictionary(a => a.Name.LocalName, a => a.Value));
        }
        else if (bundle) ReadProtoNode(bytes, 0);
        else ReadBinaryXml(bytes, ct);
        if (!Fields.ContainsKey("Application ID")) throw new InvalidDataException("Missing Android package identifier.");
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var parts = entry.FullName.Split('/');
            if (parts.Length == (bundle ? 4 : 3) && parts[^3] == "lib" && parts[^1].EndsWith(".so", StringComparison.Ordinal)
                && parts[^2].Length is > 0 and < 64 && architectures.Count < 32)
                architectures.Add(parts[^2]);
        }
    }

    void AndroidElement(string element, Dictionary<string, string> attributes)
    {
        string? Get(string key) => attributes.GetValueOrDefault(key);
        switch (element)
        {
            case "manifest":
                Add("Application ID", Get("package"));
                Add("Version", Get("versionName"));
                Add("Build number", Get("versionCode"));
                break;
            case "application": Add("Application", Get("label")); break;
            case "uses-sdk":
                Add("Minimum SDK", Get("minSdkVersion"));
                Add("Target SDK", Get("targetSdkVersion"));
                break;
            case "uses-permission" or "uses-permission-sdk-23" or "uses-permission-sdk-m":
                if (Get("name") is { Length: > 0 and <= 512 } permission && permissions.Count < 512)
                    permissions.Add(permission);
                break;
        }
    }
}
