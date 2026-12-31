using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace BuildFinch;

internal sealed partial class MobilePackage
{
    void ReadApple(ZipArchive zip, CancellationToken ct)
    {
        var entries = zip.Entries.Where(e => e.FullName.StartsWith("Payload/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".app/Info.plist", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 2)
            .Take(2).ToArray();
        if (entries.Length != 1) throw new InvalidDataException("Expected one top-level app Info.plist.");
        var bytes = ReadEntry(entries[0], ct);
        var info = new Dictionary<string, string>();
        if (bytes.AsSpan().StartsWith("bplist00"u8)) ReadBinaryPlist(bytes, info);
        else
        {
            var dict = Xml(bytes).Element("dict") ?? throw new InvalidDataException();
            foreach (var key in dict.Elements("key"))
            {
                if (key.NextNode is System.Xml.Linq.XElement value && value.Name.LocalName is "string" or "integer")
                    info.Add(key.Value, value.Value);
            }
        }
        string? Get(string key) => info.GetValueOrDefault(key);
        Add("Application", Get("CFBundleDisplayName") ?? Get("CFBundleName"));
        Add("Application ID", Get("CFBundleIdentifier"));
        if (!Fields.ContainsKey("Application ID")) throw new InvalidDataException("Missing iOS bundle identifier.");
        Add("Version", Get("CFBundleShortVersionString"));
        Add("Build number", Get("CFBundleVersion"));
        Add("Minimum iOS", Get("MinimumOSVersion"));
        Add("SDK", Get("DTSDKName"));
        foreach (string key in info.Keys.Where(k => k.Length < 256 && k.EndsWith("UsageDescription", StringComparison.Ordinal)).Take(512))
            permissions.Add(key);
        if (Get("CFBundleExecutable") is not { Length: > 0 and < 256 } executable || executable.IndexOfAny(['/', '\\']) >= 0) return;
        var binary = zip.GetEntry(entries[0].FullName[..^10] + executable);
        if (binary == null) return;
        using var input = binary.Open();
        Span<byte> header = stackalloc byte[8 + 32 * 32];
        int n = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        if (n < 8) return;
        void Cpu(uint cpu)
        {
            architectures.Add(cpu switch
            {
                0x100000c => "arm64", 12 => "arm", 0x1000007 => "x86_64", 7 => "x86", _ => $"CPU 0x{cpu:X}"
            });
        }
        var magic = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (magic is 0xcafebabe or 0xcafebabf)
        {
            int stride = magic == 0xcafebabe ? 20 : 32;
            uint count = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
            if (count > 32 || 8 + count * stride > n) throw new InvalidDataException();
            for (int i = 0; i < count; i++) Cpu(BinaryPrimitives.ReadUInt32BigEndian(header[(8 + i * stride)..]));
        }
        else if (magic is 0xCEFAEDFE or 0xCFFAEDFE) Cpu(U32(header, 4));
    }

    // Only follow scalar entries of the top-level dictionary. Nested object graphs are never traversed.
    static void ReadBinaryPlist(byte[] data, Dictionary<string, string> info)
    {
        int trailer = data.Length - 32;
        if (trailer < 8) throw new InvalidDataException();
        int Number(int pos, int width)
        {
            if (width is not (1 or 2 or 4 or 8)) throw new InvalidDataException();
            int value = 0;
            foreach (var b in data.AsSpan(pos, width)) value = checked(value * 256 + b);
            return value;
        }
        int offsetSize = data[trailer + 6], refSize = data[trailer + 7];
        int objects = Number(trailer + 8, 8), table = Number(trailer + 24, 8);
        int Offset(int id)
        {
            if (id >= objects) throw new InvalidDataException();
            int offset = Number(checked(table + id * offsetSize), offsetSize);
            if (offset < 8 || offset >= table) throw new InvalidDataException();
            return offset;
        }
        int Length(ref int pos)
        {
            int count = data[pos++] & 15;
            if (count != 15) return count;
            byte marker = data[pos++];
            if (marker is < 0x10 or > 0x13) throw new InvalidDataException();
            int width = 1 << (marker & 15);
            count = Number(pos, width);
            pos += width;
            return count;
        }
        string? Scalar(int reference)
        {
            int pos = Offset(Number(reference, refSize));
            int type = data[pos] >> 4;
            if (type == 1 && data[pos] <= 0x12) return Number(pos + 1, 1 << (data[pos] & 15)).ToString();
            if (type is not (5 or 6 or 7)) return null;
            int length = Length(ref pos);
            if (length > 4096) return null;
            return type == 6 ? Encoding.BigEndianUnicode.GetString(data, pos, length * 2) : Encoding.UTF8.GetString(data, pos, length);
        }
        int root = Offset(Number(trailer + 16, 8));
        if (data[root] >> 4 != 13) throw new InvalidDataException();
        int entries = Length(ref root);
        if (entries > 2048) throw new InvalidDataException();
        for (int i = 0; i < entries; i++)
            if (Scalar(root + i * refSize) is { } name && Scalar(root + (entries + i) * refSize) is { } value)
                info.Add(name, value);
    }
}
