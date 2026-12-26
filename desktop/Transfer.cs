using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace QuantumOps;

record DownloadResult(long Bytes, string Sha256, bool ServerChecked);
record TransferProgress(long Bytes, long? Total, double Rate, bool Checking = false)
{
    public double? Percent => Total > 0 ? Bytes * 100d / Total : null;
    public string Display
    {
        get
        {
            if (Checking) return "Checking SHA-256…";
            var percent = Percent is double value ? $"{Math.Floor(value)}%   ·   " : "";
            var eta = Total > Bytes && Rate > 0
                ? $"   ·   {TimeSpan.FromSeconds(Math.Ceiling(Math.Min(86400 * 999, (Total.Value - Bytes) / Rate))):g} left"
                : "";
            return $"{percent}{Size(Bytes)}   ·   {Size(Rate)}/s{eta}";
        }
    }
    public static string Size(double n) => n >= 1048576 ? $"{n / 1048576:0.0} MiB" :
        n >= 1024 ? $"{n / 1024:0.0} KiB" : $"{n:0} B";
}

// Pause reads on the open response. Never append bytes from a different request.
sealed class PauseGate
{
    volatile TaskCompletionSource? pending;
    public bool Paused => pending != null;
    public void Pause() => pending ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Resume() => Interlocked.Exchange(ref pending, null)?.TrySetResult();
    public Task Wait(CancellationToken ct) => pending?.Task.WaitAsync(ct) ?? Task.CompletedTask;
}

partial class BuildsClient
{
    internal static async Task<string> HashFile(string path, CancellationToken ct)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, ct).ConfigureAwait(false));
    }

    public async Task<DownloadResult> Download(string path, Build build, string destination,
        IProgress<TransferProgress> progress, CancellationToken ct, PauseGate? gate = null)
    {
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var response = await OpenArchive(path, build, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.OK ||
                response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() is "text/html" or "application/json")
                throw new InvalidDataException("Expected a complete build archive.");

            var length = response.Content.Headers.ContentLength;
            await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            long total = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[131072];
                var timer = Stopwatch.StartNew();
                long previous = 0;
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    if (gate?.Paused == true)
                    {
                        await gate.Wait(ct).ConfigureAwait(false);
                        timer.Restart();
                        previous = total;
                    }
                    stall.CancelAfter(TimeSpan.FromMinutes(2));
                    int n = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                    stall.CancelAfter(Timeout.Infinite);
                    if (n == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, n);
                    total += n;
                    if (timer.ElapsedMilliseconds < 250) continue;
                    progress.Report(new(total, length, (total - previous) / timer.Elapsed.TotalSeconds));
                    previous = total;
                    timer.Restart();
                }
                if (total == 0 || (length.HasValue && total != length)) throw new InvalidDataException("Incomplete file.");
            }
            if (gate != null) await gate.Wait(ct).ConfigureAwait(false);
            progress.Report(new(total, length, 0, true));
            var expected = Convert.ToHexString(hash.GetHashAndReset());
            var serverChecked = await CheckReceipt(response, path, build, expected, ct).ConfigureAwait(false);
            if (await HashFile(temp, ct).ConfigureAwait(false) != expected)
                throw new InvalidDataException("Saved file checksum mismatch.");
            ct.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
            return new(total, expected, serverChecked);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
