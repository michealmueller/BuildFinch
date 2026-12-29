using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuildFinch;

record UpdateAsset(string Platform, string Name, long Size, string Sha256, string? Publisher = null);
sealed class UpdateRateLimitException : Exception;

sealed partial class UpdateClient
{
    public const string GitHub = "GitHub";
    internal const string Latest = "https://api.github.com/repos/michealmueller/BuildFinch/releases/latest";
    internal const string Downloads = "https://github.com/michealmueller/BuildFinch/releases/download/";
    internal static readonly string PreviousRelease = typeof(UpdateClient).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().Single(a => a.Key == "PreviousRelease").Value!;
    // Older packages use a different installation identity and signed manifest product.
    internal Version LastIncompatibleRelease { get; init; } = new(3, 10, 1);
    internal bool CanRollBack => Version.Parse(PreviousRelease) > LastIncompatibleRelease;
    const int MaxNotes = 4096;
    const long MaxPackage = 512L * 1024 * 1024;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict
    };

    record ReleaseAsset(string Name);
    record GitHubInfo([property: JsonPropertyName("tag_name")] string Tag, bool? Draft,
        bool? Prerelease, string? Body, ReleaseAsset[] Assets);
    internal record SignedManifest(string Product, string Version, string[] Targets, UpdateAsset[] Files);

    // Use the requested version, never a field inside the unverified listing.
    internal static byte[] PublicKey(string version)
    {
        if (!Version.TryParse(version, out var parsed) || parsed.Build < 0 ||
            parsed.Revision >= 0 || parsed.ToString() != version) throw new CryptographicException();
        var resource = parsed <= new Version(3, 5, 1) ? "UpdatePublicKey" : "ActionsUpdatePublicKey";
        using var stream = typeof(UpdateClient).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return Convert.FromBase64String(reader.ReadToEnd());
    }

    // The release body is untrusted plain text. Never follow URLs from API fields or notes.
    async Task<UpdateResult> GitHubRelease(string platform, CancellationToken ct)
    {
        var data = await ReadGitHub(new Uri(Latest), 512 * 1024, ct).ConfigureAwait(false);
        var info = JsonSerializer.Deserialize<GitHubInfo>(data, Json);
        if (info?.Draft != false || info.Prerelease != false || !Version.TryParse(info.Tag, out var version)
            || version.Build < 0 || version.Revision >= 0 || version.ToString() != info.Tag)
            return new(UpdateState.Invalid);
        if (version <= Version.Parse(AppPreferences.Version)) return new(UpdateState.Current);
        if (!Extensions.ContainsKey(platform)) return new(UpdateState.Unsupported);
        var name = PackageName(info.Tag, platform);
        bool HasOne(string file) => info.Assets?.Count(a => a?.Name == file) == 1;
        if (!HasOne("updates.json") || !HasOne("updates.json.sig")) return new(UpdateState.Untrusted);
        var root = new Uri($"{Downloads}{version}/");
        var release = await ReadManifest(info.Tag, ct).ConfigureAwait(false);
        if (!release.Targets.Contains(platform)) return new(UpdateState.Unsupported);
        var asset = release.Files.Single(a => a.Platform == platform);
        if (!HasOne(name)) return new(UpdateState.Untrusted);
        var notes = info.Body?.Trim() ?? "";
        if (notes.Length > MaxNotes) notes = notes[..MaxNotes] + "…";
        return new(UpdateState.Available, info.Tag, new(root, name), Asset: asset, Notes: notes);
    }

    async Task<SignedManifest> ReadManifest(string version, CancellationToken ct)
    {
        var root = new Uri($"{Downloads}{version}/");
        var manifest = await ReadGitHub(new(root, "updates.json"), MaxBytes, ct).ConfigureAwait(false);
        var signature = await ReadGitHub(new(root, "updates.json.sig"), 64, ct).ConfigureAwait(false);
        return Authenticate(manifest, signature, version);
    }

    // Recovery can only access the two releases identified by the running binary.
    internal async Task<UpdateResult> RecoveryPackage(bool fallback, CancellationToken ct)
    {
        var version = fallback ? AppPreferences.Version : PreviousRelease;
        if (!CanRollBack || !Version.TryParse(PreviousRelease, out var previous) || previous.Build < 0 || previous.Revision >= 0 ||
            previous.ToString() != PreviousRelease || previous >= Version.Parse(AppPreferences.Version))
            throw new InvalidDataException();
        var manifest = await ReadManifest(version, ct).ConfigureAwait(false);
        var file = manifest.Files.SingleOrDefault(a => a.Platform == Platform) ?? throw new InvalidDataException();
        return new(UpdateState.Available, version, new Uri($"{Downloads}{version}/{file.Name}"), Asset: file);
    }

    internal SignedManifest Authenticate(byte[] data, byte[] signature, string version)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(trustedKey ?? PublicKey(version), out _);
        if (signature.Length != 64 || !key.VerifyData(data, signature, HashAlgorithmName.SHA256))
            throw new CryptographicException();
        var manifest = JsonSerializer.Deserialize<SignedManifest>(data, Json);
        if (manifest?.Product != "BuildFinch" || manifest.Version != version ||
            manifest.Targets is not { Length: > 0 } targets || manifest.Files == null ||
            targets.Distinct().Count() != targets.Length || manifest.Files.Length != targets.Length ||
            manifest.Files.Any(a => a == null) || manifest.Files.Select(a => a.Platform).Distinct().Count() != targets.Length)
            throw new CryptographicException();
        foreach (var file in manifest.Files)
        {
            if (file.Platform == null || !targets.Contains(file.Platform) ||
                !Extensions.ContainsKey(file.Platform) ||
                file.Name != PackageName(version, file.Platform) || !PublisherCheck.ValidPin(file) ||
                file.Size is <= 0 or > MaxPackage || file.Sha256 is not { Length: 64 } || !file.Sha256.All(Uri.IsHexDigit))
                throw new CryptographicException();
        }
        return manifest;
    }

    async Task<byte[]> ReadGitHub(Uri uri, int max, CancellationToken ct)
    {
        using var response = await OpenGitHub(uri, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength > max) throw new InvalidDataException();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = new byte[max + 1];
        int n = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct).ConfigureAwait(false);
        if (n > max) throw new InvalidDataException();
        return buffer[..n];
    }

    async Task<HttpResponseMessage> OpenGitHub(Uri uri, CancellationToken ct)
    {
        // One redirect from the fixed GitHub download endpoint to GitHub's HTTPS asset host.
        for (int hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("BuildFinch/" + AppPreferences.Version);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
                    throw new UpdateRateLimitException();
                if (response.StatusCode != HttpStatusCode.Redirect) throw new HttpRequestException();
                if (hop != 0 || uri.Host != "github.com" || response.Headers.Location is not { IsAbsoluteUri: true } next ||
                    next is not { Scheme: "https", Host: "release-assets.githubusercontent.com", IsDefaultPort: true,
                                  UserInfo.Length: 0, Fragment.Length: 0 })
                    throw new InvalidDataException();
                uri = next;
            }
        }
    }
}
