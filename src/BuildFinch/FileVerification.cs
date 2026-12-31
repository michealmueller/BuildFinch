using System.Security.Cryptography;
using System.Text;

namespace BuildFinch;

internal record FileDigest(string Name, long Size, string Sha256)
{
    internal static async Task<FileDigest> ReadAsync(string path, FileStream file, CancellationToken ct)
    {
        var size = file.Length;
        var hash = await SHA256.HashDataAsync(file, ct).ConfigureAwait(false);
        if (file.Position != size || file.Length != size) throw new IOException();
        return new(Path.GetFileName(path), size, Convert.ToHexString(hash));
    }
}

internal static class FileVerification
{
    internal static bool Matches(FileDigest file, string expected)
    {
        expected = expected.Trim();
        if (expected.Length != 64 || !expected.All(Uri.IsHexDigit))
            throw new InvalidDataException("Enter a 64-character SHA-256 checksum.");
        return expected.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    // Match only the selected basename. Never open paths supplied by a checksum list.
    internal static string Checksum(byte[] list, string name)
    {
        string? match = null;
        using var lines = new StringReader(new UTF8Encoding(false, true).GetString(list));
        while (lines.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.Length < 67 || line[64] != ' ' || line[65] is not (' ' or '*') ||
                !line[..64].All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid SHA-256 list.");
            if (!line.AsSpan(66).SequenceEqual(name)) continue;
            if (match != null) throw new InvalidDataException("Multiple entries for this filename.");
            match = line[..64];
        }
        return match ?? throw new InvalidDataException("No entry for this exact filename.");
    }

    internal static async Task<byte[]> ReadSmall(string path, int limit, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length is 0 || stream.Length > limit) throw new InvalidDataException("Empty or oversized verification file.");
        var data = new byte[stream.Length];
        await stream.ReadExactlyAsync(data, ct);
        if (stream.ReadByte() != -1) throw new IOException();
        return data;
    }

    internal static string VerifySignature(FileDigest file, byte[]? list, byte[] signature, string? pem)
    {
        using var key = ECDsa.Create();
        if (pem == null)
        {
            var pin = UpdateClient.PublicKey(AppPreferences.Version);
            key.ImportSubjectPublicKeyInfo(pin, out _);
        }
        else
        {
            var block = PemEncoding.Find(pem);
            if (!pem.AsSpan()[block.Label].SequenceEqual("PUBLIC KEY") ||
                pem.Trim() != pem[block.Location]) throw new InvalidDataException("Choose a single PEM public key.");
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pem[block.Base64Data]), out int read);
            if (read != block.DecodedDataLength) throw new InvalidDataException("Invalid public key.");
        }
        var digest = list == null ? Convert.FromHexString(file.Sha256) : SHA256.HashData(list);
        if (!key.VerifyHash(digest, signature, DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException();
        return Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
    }
}
