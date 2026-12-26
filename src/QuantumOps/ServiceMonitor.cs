using System.Diagnostics;
using System.Net.Security;

namespace QuantumOps;

record ServiceReading(DateTimeOffset At, string Result, int? Status, long Milliseconds, DateTimeOffset? Expires)
{
    public bool Up => Status is >= 200 and < 300;
    public bool Slow => Up && Milliseconds >= 1000;
    public bool Expiring => Expires is { } end && end <= At.AddDays(14);
    public string State => !Up ? "Down" : Slow ? "Slow" : "Healthy";
}

record MonitoredService(string Name, string Url, bool Paused, ServiceReading[] History)
{
    public ServiceReading? Latest => History.LastOrDefault();
}

record MonitorOptions(MonitoredService[] Services, int Minutes = 5, bool Alerts = false);

static class ServiceProbe
{
    public static Uri? Endpoint(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 512 ||
            text.Any(char.IsControl) || text.IndexOfAny(['?', '#', '@', '\\']) >= 0 ||
            !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.AbsoluteUri.Length > 512 || uri.Host.Length == 0 || uri.UserInfo.Length > 0 || uri.Port == 0) return null;
        return uri;
    }

    public static async Task<ServiceReading> Check(Uri endpoint, CancellationToken stop)
    {
        DateTimeOffset? expiry = null;
        // A fresh connection gives each check the current leaf certificate, even after renewal.
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                expiry = certificate?.NotAfter.ToUniversalTime();
                return errors == SslPolicyErrors.None;
            }
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        var timer = Stopwatch.StartNew();
        var (result, status) = await Request(client, endpoint, stop);
        return new(DateTimeOffset.UtcNow, result, status, timer.ElapsedMilliseconds, expiry);
    }

    internal static async Task<(string Result, int? Status)> Request(HttpClient client, Uri endpoint, CancellationToken stop)
    {
        try
        {
            using var response = await client.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, stop);
            return ($"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return ("Timeout", null); }
        catch (HttpRequestException ex)
        {
            return (ex.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "DNS failure",
                HttpRequestError.SecureConnectionError => "TLS failure",
                HttpRequestError.ConnectionError => "Connection failed",
                _ => "Request failed"
            }, null);
        }
    }
}

// All state changes run on the window dispatcher. The URL stays stable across renames.
sealed class ServiceMonitor
{
    readonly LocalFile<MonitorOptions> file;
    readonly Func<Uri, CancellationToken, Task<ServiceReading>> probe;
    readonly CancellationToken stop;
    readonly Dictionary<string, CancellationTokenSource> pending = new(StringComparer.Ordinal);
    readonly SemaphoreSlim slots = new(4);
    public MonitorOptions Options { get; private set; } = new([]);
    public string? Warning => file.Warning;
    public bool Checking => pending.Count > 0;
    public event Action? Changed;
    public event Action<ActivityItem>? Alert;

    public ServiceMonitor(string folder, CancellationToken stop,
        Func<Uri, CancellationToken, Task<ServiceReading>>? probe = null)
    {
        this.stop = stop;
        this.probe = probe ?? ServiceProbe.Check;
        file = new(folder, "service-monitor.json");
        if (file.Read() is not { Services.Length: <= 32, Minutes: 1 or 5 or 15 } saved) return;
        Options = saved with { Services = saved.Services.Where(s =>
            s is { Name.Length: > 0 and <= 48, History.Length: <= 60 } && ServiceProbe.Endpoint(s.Url) != null &&
            s.History.All(r => r is { Result.Length: > 0 } && r.At < DateTimeOffset.MaxValue.AddDays(-14)))
            .DistinctBy(s => s.Url).ToArray() };
    }

    void Save(MonitorOptions next)
    {
        Options = next;
        file.Save(next);
        Changed?.Invoke();
    }

    public void Configure(int minutes, bool alerts)
    {
        if (minutes is not (1 or 5 or 15)) throw new ArgumentOutOfRangeException(nameof(minutes));
        Save(Options with { Minutes = minutes, Alerts = alerts });
    }

    static string? NameError(string name) => name.Length is 0 or > 48 || name.Any(char.IsControl)
        ? "Enter a service name up to 48 characters." : null;

    // A check or edit may have replaced the row since the caller captured it.
    MonitoredService? Current(string url) => Options.Services.FirstOrDefault(s => s.Url == url);

    public string? Rename(MonitoredService service, string name)
    {
        name = name.Trim();
        if (NameError(name) is { } error) return error;
        if (Current(service.Url) is not { } current)
            return "This service is no longer monitored.";
        if (current.Name != name) Replace(current, current with { Name = name });
        return null;
    }

    public string? Add(string name, string url)
    {
        name = name.Trim();
        if (NameError(name) is { } error) return error;
        if (ServiceProbe.Endpoint(url.Trim()) is not { } uri)
            return "Use an HTTP or HTTPS URL without credentials, query parameters or a fragment.";
        if (Options.Services.Length >= 32) return "You can monitor up to 32 services.";
        if (Options.Services.Any(s => s.Url == uri.AbsoluteUri)) return "That endpoint is already monitored.";
        var service = new MonitoredService(name, uri.AbsoluteUri, false, []);
        Save(Options with { Services = [.. Options.Services, service] });
        _ = Check(service);
        return null;
    }

    public void Change(MonitoredService service, bool remove)
    {
        if (Current(service.Url) is not { } current) return;
        service = current;
        if (pending.Remove(service.Url, out var cancel)) cancel.Cancel();
        if (remove) Save(Options with { Services = Options.Services.Where(s => s != service).ToArray() });
        else
        {
            var next = service with { Paused = !service.Paused };
            Replace(service, next);
            if (!next.Paused) _ = Check(next);
        }
    }

    void Replace(MonitoredService old, MonitoredService next) =>
        Save(Options with { Services = Options.Services.Select(s => s == old ? next : s).ToArray() });

    public Task CheckAll() => Task.WhenAll(Options.Services.Select(Check));

    async Task Check(MonitoredService service)
    {
        if (stop.IsCancellationRequested || service.Paused || pending.ContainsKey(service.Url)) return;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        pending.Add(service.Url, cancel);
        if (pending.Count == 1) Changed?.Invoke();
        ServiceReading result;
        try
        {
            await slots.WaitAsync(cancel.Token);
            try
            {
                // A slot can be granted just before a queued service is paused or removed.
                cancel.Token.ThrowIfCancellationRequested();
                result = await probe(new Uri(service.Url), cancel.Token);
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
        catch (Exception) { result = new(DateTimeOffset.UtcNow, "Check failed", null, 0, null); }
        finally
        {
            // A resumed or re-added endpoint may already own a new check.
            if (pending.GetValueOrDefault(service.Url) == cancel) pending.Remove(service.Url);
        }
        if (cancel.IsCancellationRequested || Current(service.Url) is not { } current) return;
        service = current;
        Replace(service, service with { History = [.. service.History.TakeLast(59), result] });
        if (!Options.Alerts) return;
        var previous = service.Latest;
        var title = !result.Up && previous?.Up != false ? "Service down" :
            result.Up && previous?.Up == false ? "Service recovered" :
            result.Expiring && previous?.Expiring != true ? "Certificate expiring" : null;
        if (title != null)
            Alert?.Invoke(new(title, $"{service.Name} · {result.Result}" +
                (result.Expiring ? $" · Certificate expires {result.Expires:yyyy-MM-dd}" : ""),
                result.At, !result.Up || result.Expiring));
    }
}
