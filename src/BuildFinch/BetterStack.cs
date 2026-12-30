using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BuildFinch;

// Desktop releases are public. This credential is only for a dedicated ingestion
// source. Never use an account API key, a signing secret or the Expo client.
sealed class BetterStack : IDisposable
{
    sealed record Preference(string Host, DateTimeOffset Since, bool Enabled, bool ShowNotice);
    static readonly JsonSerializerOptions PayloadOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    readonly LocalFile<Preference> choice;
    readonly TimeProvider clock;
    readonly HttpClient http;
    readonly Uri endpoint;
    readonly Queue<DiagnosticEntry> pending = new();
    int refreshCount;
    readonly Timer timer;
    CancellationTokenSource? enabled;
    DateTimeOffset since;
    long? noticeShownAt;
    bool waitingForNotice;
    Task<bool> sending = Task.FromResult(true);
    public bool Enabled { get { lock (pending) return enabled != null; } }
    public bool ShowNotice { get; private set; }

    public static BetterStack? FromBuild(string folder)
    {
        var values = typeof(BetterStack).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        return Create(folder, values.FirstOrDefault(v => v.Key == "BetterStackHost")?.Value,
            values.FirstOrDefault(v => v.Key == "BetterStackSourceToken")?.Value);
    }

    internal static BetterStack? Create(string folder, string? host, string? token, HttpMessageHandler? handler = null,
        TimeProvider? clock = null)
    {
        if (PrivateSession.Enabled || host is not { Length: <= 253 } || token is not { Length: >= 12 and <= 128 } ||
            !Regex.IsMatch(host, @"\As[0-9]+(?:\.[a-z0-9-]+)*\.betterstackdata\.com\z", RegexOptions.NonBacktracking) ||
            !Regex.IsMatch(token, @"\A[A-Za-z0-9_-]+\z", RegexOptions.NonBacktracking)) return null;
        return new BetterStack(folder, new Uri($"https://{host}/"), token, handler, clock ?? TimeProvider.System);
    }

    BetterStack(string folder, Uri target, string token, HttpMessageHandler? handler, TimeProvider clock)
    {
        this.clock = clock;
        endpoint = target;
        choice = new(folder, "diagnostic-sharing.json");
        http = new(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
        }) { Timeout = TimeSpan.FromSeconds(5) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        timer = new Timer(state => { _ = FlushAsync(); });
        var now = clock.GetUtcNow();
        var saved = choice.Read();
        if (saved == null && choice.Warning == null)
        {
            // Only a genuinely new profile gets the default. Never replace a preference
            // that was unreadable or appeared between reading and saving.
            saved = new(target.Host, now, Enabled: true, ShowNotice: true);
            if (!choice.Save(saved, overwrite: false)) return;
        }
        if (saved is not { Enabled: true } || saved.Host != target.Host ||
            saved.Since <= DateTimeOffset.UnixEpoch || saved.Since > now) return;
        ShowNotice = waitingForNotice = saved.ShowNotice;
        Enable(saved.Since);
    }

    public void NoticeShown()
    {
        lock (pending) noticeShownAt ??= clock.GetTimestamp();
    }

    public void DismissNotice()
    {
        lock (pending)
        {
            if (!ShowNotice || enabled == null) return;
            // A failed dismissal simply shows the notice again on the next launch.
            choice.Save(new(endpoint.Host, since, Enabled: true, ShowNotice: false));
            ShowNotice = false;
        }
    }

    void Enable(DateTimeOffset start)
    {
        since = start;
        enabled = new();
        timer.Change(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    }

    void Stop()
    {
        timer.Change(Timeout.Infinite, Timeout.Infinite);
        DiscardPending();
        enabled?.Cancel();
        enabled?.Dispose();
        enabled = null;
    }

    public bool SetEnabled(bool value)
    {
        lock (pending)
        {
            Stop();
            ShowNotice = waitingForNotice = false;
            var now = clock.GetUtcNow();
            if (!choice.Save(new(endpoint.Host, now, value, ShowNotice: false))) return false;
            if (value) Enable(now);
            return true;
        }
    }

    public void Enqueue(DiagnosticEntry entry)
    {
        lock (pending)
        {
            if (enabled == null || entry.Time < since || !Enum.IsDefined(entry.Code)) return;
            if (pending.Count >= 64) pending.Dequeue();
            pending.Enqueue(entry);
        }
    }

    // A successful background poll never creates a log row or triggers an upload.
    // Carry the total on one event in the next ordinary batch, including shutdown.
    public void CountRefresh()
    {
        lock (pending)
            if (enabled != null) refreshCount++;
    }

    public void DiscardPending()
    {
        lock (pending)
        {
            pending.Clear();
            refreshCount = 0;
        }
    }

    public void FlushOnExit()
    {
        // Bound the delay even when the service is offline or the process is failing.
        try { FlushAsync().Wait(TimeSpan.FromMilliseconds(500)); }
        catch (AggregateException) { }
    }

    // No persistent upload queue, redirects, retries, identifiers or user-provided fields.
    public Task<bool> FlushAsync()
    {
        lock (pending)
        {
            if (enabled == null || pending.Count == 0 || !sending.IsCompleted) return sending;
            // A hidden login or early shutdown must not bypass the initial opt-out window.
            if (waitingForNotice)
            {
                if (noticeShownAt is not long start || clock.GetElapsedTime(start) < TimeSpan.FromSeconds(30))
                    return sending;
                waitingForNotice = false;
            }
            var batch = pending.ToArray();
            var refreshes = refreshCount;
            DiscardPending();
            return sending = PostAsync(batch, enabled.Token, refreshes);
        }
    }

    public Task<bool> TestAsync()
    {
        lock (pending)
        {
            if (enabled == null) return Task.FromResult(false);
            return PostAsync([], enabled.Token);
        }
    }

    async Task<bool> PostAsync(DiagnosticEntry[] batch, CancellationToken token, int refreshes = 0)
    {
        try
        {
            var platform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
            object payload = batch.Length == 0
                ? new { message = "BuildFinch test event", level = "info", version = AppPreferences.Version, platform }
                : batch.Select((item, index) => new
                {
                    dt = item.Time.UtcDateTime, message = item.Message.Text, area = item.Message.Area,
                    level = item.Message.Severity.ToString().ToLowerInvariant(),
                    code = item.Code.ToString(), version = AppPreferences.Version, platform,
                    refresh_count = index == batch.Length - 1 && refreshes > 0 ? refreshes : (int?)null
                }).ToArray();
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                { Content = JsonContent.Create(payload, options: PayloadOptions) };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or ObjectDisposedException)
        { return false; }
    }

    public void Dispose()
    {
        lock (pending)
        {
            Stop();
            timer.Dispose();
            http.Dispose();
        }
    }
}
