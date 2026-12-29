using System.Runtime.InteropServices;
using System.Text.Json;

namespace BuildFinch;

enum UpdateState { Unconfigured, Checking, Current, Available, Unsupported, Invalid, Offline, Timeout, RateLimited, Untrusted, Downloading, Ready, Canceled, Interrupted, IntegrityFailure, Installing, InstallFailed, Skipped, Deferred, Installed, PublisherBlocked }

record UpdateResult(UpdateState State, string? Version = null, Uri? Package = null, string? Folder = null,
    UpdateAsset? Asset = null, string? Notes = null)
{
    public string Message => State switch
    {
        UpdateState.Unconfigured => "Choose a release source to check for updates.",
        UpdateState.Checking => "Checking for updates…",
        UpdateState.Current => "Up to date with this source.",
        UpdateState.Available => $"BuildFinch {Version} is available.",
        UpdateState.Unsupported => "This release has no package for your platform.",
        UpdateState.Invalid => "Invalid release listing. Check the source.",
        UpdateState.Timeout => "Check timed out. Try again later.",
        UpdateState.Untrusted => "Update blocked. The release signature or package metadata could not be verified.",
        UpdateState.PublisherBlocked => "Update blocked. The installer does not meet the publisher verification policy.",
        UpdateState.RateLimited => "GitHub rate limit reached. Try again later.",
        UpdateState.Downloading => $"Downloading BuildFinch {Version}…",
        UpdateState.Ready => $"BuildFinch {Version} verified and ready to install.",
        UpdateState.Canceled => "Download canceled. You can retry.",
        UpdateState.Interrupted => "Download interrupted. Check your connection and available disk space, then retry.",
        UpdateState.IntegrityFailure => "Update blocked. The file did not match its signed SHA-256 or size. Download it again.",
        UpdateState.Installing => "Starting the verified update…",
        UpdateState.InstallFailed => "Update did not finish. Check installer permissions and retry, or install manually from GitHub.",
        UpdateState.Skipped => $"Skipping {Version}. Check manually to see it again.",
        UpdateState.Deferred => $"Reminder set for BuildFinch {Version}.",
        UpdateState.Installed => "Update installed.",
        _ => "Cannot reach the release source. Check the address and connection."
    };
}

sealed partial class UpdateClient(HttpMessageHandler? handler = null, byte[]? trustedKey = null) : IDisposable
{
    record Release(string Product, string Version, string[] Targets);
    const int MaxBytes = 16384;
    static readonly Dictionary<string, string> Extensions = new()
    {
        ["win-x64"] = "msi", ["linux-x64"] = "tar.gz", ["osx-x64"] = "pkg", ["osx-arm64"] = "pkg"
    };

    // Signed releases through 3.10.0 keep their original filenames for rollback.
    internal static string PackageName(string version, string platform)
    {
        var product = Version.Parse(version) <= new Version(3, 10, 0) ? "QuantumOps" : "BuildFinch";
        return $"{product}-{version}-{platform}.{Extensions[platform]}";
    }

    // Deliberately independent of Expo's authenticated client.
    readonly HttpClient http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = Timeout.InfiniteTimeSpan };

    public static string Platform => (OperatingSystem.IsWindows() ? "win" :
        OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public static bool Valid(string source) =>
        !string.IsNullOrWhiteSpace(source) && source.Length <= 2048 && !source.Any(char.IsControl) &&
        (source == GitHub || Path.IsPathFullyQualified(source) && source.IndexOfAny(Path.GetInvalidPathChars()) < 0 ||
         Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
         uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "" && !source.Contains('\\'));

    public async Task<UpdateResult> Check(string source, string platform, CancellationToken ct)
    {
        if (!Valid(source)) return new(UpdateState.Invalid);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            if (source == GitHub) return await GitHubRelease(platform, timeout.Token).ConfigureAwait(false);
            Uri? listing = null;
            string? folder = null;
            byte[] data;
            if (Path.IsPathFullyQualified(source))
            {
                folder = Path.GetFullPath(source);
                // Network shares can block synchronously while opening a file.
                data = await Task.Run(() => ReadLocal(folder), timeout.Token).WaitAsync(timeout.Token);
            }
            else
            {
                listing = new Uri(source.TrimEnd('/') + "/updates.json");
                using var response = await http.GetAsync(listing, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxBytes) return new(UpdateState.Invalid);
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                data = new byte[MaxBytes + 1];
                int count = await stream.ReadAtLeastAsync(data, data.Length, false, timeout.Token);
                if (count > MaxBytes) return new(UpdateState.Invalid);
                Array.Resize(ref data, count);
            }
            var release = JsonSerializer.Deserialize<Release>(data, JsonSerializerOptions.Web);
            if (release?.Product != "QuantumOps" || release.Targets == null ||
                !Version.TryParse(release.Version, out var latest) || latest.Build < 0 ||
                latest.Revision >= 0 || latest.ToString() != release.Version) return new(UpdateState.Invalid);
            if (latest <= Version.Parse(AppPreferences.Version)) return new(UpdateState.Current);
            if (!Extensions.ContainsKey(platform) || !release.Targets.Contains(platform))
                return new(UpdateState.Unsupported);

            // Never execute an installer or follow a URL supplied by the manifest.
            var name = PackageName(release.Version, platform);
            if (folder != null && !await Task.Run(() => File.Exists(Path.Combine(folder, name)), timeout.Token)
                .WaitAsync(timeout.Token)) return new(UpdateState.Invalid);
            return new(UpdateState.Available, latest.ToString(), listing == null ? null : new Uri(listing, name), folder);
        }
        catch (UpdateRateLimitException) { return new(UpdateState.RateLimited); }
        catch (System.Security.Cryptography.CryptographicException) { return new(UpdateState.Untrusted); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(UpdateState.Timeout); }
        catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException or UriFormatException)
        { return new(UpdateState.Invalid); }
        catch (Exception e) when (e is IOException or HttpRequestException or UnauthorizedAccessException or NotSupportedException)
        { return new(UpdateState.Offline); }
    }

    static byte[] ReadLocal(string folder)
    {
        using var file = File.OpenRead(Path.Combine(folder, "updates.json"));
        long size = file.Length;
        if (size > MaxBytes) throw new InvalidDataException();
        var bytes = new byte[size];
        file.ReadExactly(bytes);
        return bytes;
    }

    public void Dispose() => http.Dispose();
}
