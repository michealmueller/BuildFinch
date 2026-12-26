namespace QuantumOps;

record Page(string Source, string ProjectName, Build[] Builds, string? Owner = null)
{
    internal AccountAccess? Access { get; init; }
}
record Build(string Id, string Platform, string Status, string? BuildProfile, string? AppVersion,
    string? AppBuildVersion, DateTimeOffset CreatedAt, bool Expired, string? FileType, string? PageUrl,
    string? GitCommitHash = null, string? GitCommitMessage = null, string? Channel = null,
    string? Distribution = null, DateTimeOffset? CompletedAt = null, DateTimeOffset? ExpirationDate = null,
    string? InitiatedBy = null)
{
    public string? ProjectSlug { get; init; }
    public int? BuildDurationMs { get; init; }
    public int? QueueDurationMs { get; init; }
    public string? ErrorCode { get; init; }
    string ProjectLabel => string.IsNullOrWhiteSpace(ProjectSlug) ? "Expo" : ProjectSlug.Trim();
    public string EnvironmentName => BuildProfile?.Trim().ToLowerInvariant().Split('-', '_')[0] switch
    {
        "production" or "prod" => "Production",
        "development" or "dev" => "Development",
        "preview" => "Preview",
        "staging" or "stage" => "Staging",
        _ => "Other"
    };
    public string PlatformName => Platform == "IOS" ? "iOS" : Platform == "ANDROID" ? "Android" : Platform;
    public string StatusName => Status switch
    {
        "FINISHED" => "Finished", "ERRORED" => "Failed", "CANCELED" => "Canceled",
        "IN_QUEUE" => "Queued", "IN_PROGRESS" => "Building", _ => Status.Replace('_', ' ')
    };
    public bool IsExpired => Expired || ExpirationDate <= DateTimeOffset.UtcNow;
    public bool Available => Status == "FINISHED" && !IsExpired && FileType != null;
    public bool Installable => Available && DeviceFormat;
    public bool ExpiringSoon => Available && ExpirationDate <= DateTimeOffset.UtcNow.AddHours(48);

    public string? Remaining
    {
        get
        {
            if (IsExpired) return "Expired";
            if (ExpirationDate is not { } end || !Available) return null;
            var left = end - DateTimeOffset.UtcNow;
            if (left.TotalHours > 48) return $"{(int)left.TotalDays}d left";
            if (left.TotalHours >= 1) return $"{(int)left.TotalHours}h left";
            return left.TotalMinutes < 1 ? "<1m left" : $"{(int)left.TotalMinutes}m left";
        }
    }

    internal string? ShareSummary()
    {
        if (ExpoPage is not { } url) return null;
        static string Clean(string? text) => string.IsNullOrWhiteSpace(text) ? "—" :
            string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return string.Join(Environment.NewLine,
            $"{ProjectLabel} · {PlatformName} {Clean(AppVersion)} ({Clean(AppBuildVersion)})",
            $"{EnvironmentName} · {StatusName} · {(IsExpired ? "Expired" : FileType?.ToUpperInvariant() ?? "No archive")}",
            $"Commit · {Clean(GitCommitMessage)}", url.AbsoluteUri);
    }
    bool DeviceFormat => (Platform, FileType, Distribution) is ("ANDROID", "apk", _) or ("IOS", "ipa", "INTERNAL");

    public string InstallHint => (Platform, FileType, Installable) switch
    {
        ("ANDROID", "apk", true) => "Android APK. A newer version on your phone can prevent installation.",
        ("IOS", "ipa", true) => "Internal iOS build. Your device must be eligible for this provisioning profile.",
        ("ANDROID", "aab", _) => "Google Play bundle. Choose an APK to install directly on Android.",
        ("IOS", "ipa", _) when Distribution == "STORE" => "Store build. Use TestFlight or the App Store after distribution.",
        _ => "This build has no available phone installer."
    };

    public Uri? ExpoPage
    {
        get
        {
            if (PageUrl is not { Length: <= 1000 } || !Uri.TryCreate(PageUrl, UriKind.Absolute, out var url) ||
                url is not { Scheme: "https", Host: "expo.dev", IsDefaultPort: true, UserInfo.Length: 0,
                    Query.Length: 0, Fragment.Length: 0 } ||
                url.AbsolutePath.Split('/') is not ["", "accounts", { Length: > 0 }, "projects", { Length: > 0 }, "builds", var id]
                || id.Length == 0 || id != Id || PageUrl != url.AbsoluteUri) return null;
            return url;
        }
    }

    public string FileName
    {
        get
        {
            static string Part(string value, int limit) => new(value.Take(limit)
                .Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c : '_').ToArray());
            var slug = Part(ProjectLabel, 80).Trim('.');
            if (slug.Length == 0) slug = "Expo";
            var version = Part($"{PlatformName}-{AppVersion}-{AppBuildVersion}", 85);
            var extension = new string((FileType ?? "").Where(char.IsAsciiLetterOrDigit).Take(10).ToArray());
            return $"{slug}-{version}-{Part(Id, 8)}" + (extension.Length == 0 ? "" : "." + extension);
        }
    }
}

abstract partial class BuildsClient : IDisposable
{
    public abstract Task<string> ProjectPath(CancellationToken ct);
    public abstract Task<Page> List(string path, int offset, CancellationToken ct);
    public abstract Task<Build?> Favorite(string path, string id, CancellationToken ct);
    protected abstract Task<HttpResponseMessage> OpenArchive(string path, Build build, CancellationToken ct);
    protected virtual Task<bool> CheckReceipt(HttpResponseMessage response, string path, Build build,
        string expected, CancellationToken ct) => Task.FromResult(false);
    public abstract void Dispose();
}
