using System.Security.Cryptography;

namespace QuantumOps;

sealed partial class UpdateClient
{
    internal static string PackagePath(string folder, UpdateAsset asset) =>
        Path.Combine(folder, "updates", asset.Name);

    internal static async Task<bool> Matches(FileStream file, UpdateAsset asset, CancellationToken ct)
    {
        if (file.Length != asset.Size) return false;
        var digest = await SHA256.HashDataAsync(file, ct).ConfigureAwait(false);
        file.Position = 0;
        return digest.AsSpan().SequenceEqual(Convert.FromHexString(asset.Sha256));
    }

    internal static void CleanInterrupted(string folder, string version)
    {
        if (!Version.TryParse(version, out var parsed) || parsed.ToString() != version ||
            !Extensions.TryGetValue(Platform, out var ext)) return;
        try { File.Delete(Path.Combine(folder, "updates", $"QuantumOps-{parsed}-{Platform}.{ext}.part")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Only called for a release authenticated in this process. Never trust a saved URL or local receipt.
    internal async Task<UpdateState> DownloadUpdate(UpdateResult release, string folder,
        IProgress<long> progress, CancellationToken ct, bool cacheOnly = false)
    {
        var asset = release.Asset!;
        var target = PackagePath(folder, asset);
        var partial = target + ".part";
        try
        {
            if (asset.Platform != Platform || release.Package?.AbsoluteUri != $"{Downloads}{release.Version}/{asset.Name}")
                return UpdateState.Untrusted;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Delete(partial);
            if (File.Exists(target))
            {
                using var cached = File.OpenRead(target);
                if (await Matches(cached, asset, ct).ConfigureAwait(false)) return UpdateState.Ready;
            }
            if (cacheOnly) return UpdateState.IntegrityFailure;
            using var response = await OpenGitHub(release.Package, ct).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long length && length != asset.Size)
                return UpdateState.IntegrityFailure;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            long count = 0;
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                var bytes = new byte[131072];
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    int n = await stream.ReadAsync(bytes, stall.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    count += n;
                    if (count > asset.Size) return UpdateState.IntegrityFailure;
                    await output.WriteAsync(bytes.AsMemory(0, n), ct).ConfigureAwait(false);
                    progress.Report(count);
                }
                output.Position = 0;
                if (!await Matches(output, asset, ct).ConfigureAwait(false)) return UpdateState.IntegrityFailure;
            }
            ct.ThrowIfCancellationRequested();
            File.Move(partial, target, true);
            return UpdateState.Ready;
        }
        catch (OperationCanceledException) { return ct.IsCancellationRequested ? UpdateState.Canceled : UpdateState.Timeout; }
        catch (UpdateRateLimitException) { return UpdateState.RateLimited; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException)
        { return UpdateState.Interrupted; }
        finally
        {
            try { File.Delete(partial); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

record UpdateHistory(string? Skip = null, string? RemindVersion = null, DateTimeOffset? Until = null,
    string? Pending = null, string? Incomplete = null, string? RollbackFrom = null)
{
    public UpdateState Decision(string version, DateTimeOffset now) =>
        version == Skip ? UpdateState.Skipped :
        version == RemindVersion && now < Until ? UpdateState.Deferred : UpdateState.Available;

    public UpdateState Recovery(Version current) =>
        Version.TryParse(Pending, out var installing)
            ? (RollbackFrom == null ? current >= installing : current == installing) ? UpdateState.Installed : UpdateState.InstallFailed
            : Incomplete != null ? UpdateState.Interrupted : UpdateState.Unconfigured;

    public static TimeSpan Interval(AppOptions options) =>
        !options.AutoUpdates ? TimeSpan.Zero : TimeSpan.FromDays(options.WeeklyUpdates ? 7 : 1);
}
