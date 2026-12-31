using System.Diagnostics;
using System.Net.Security;

namespace BuildFinch;

record ServiceReading(DateTimeOffset At, string Result, int? Status, long Milliseconds, DateTimeOffset? Expires,
    int SlowAfterMs = 1000)
{
    public bool Up => Status is >= 200 and < 300;
    [System.Text.Json.Serialization.JsonIgnore]
    public DomainFinding[] Inspection { get; init; } = [];
    public bool Slow => Up && Milliseconds >= SlowAfterMs;
    public bool Expiring => NearExpiry(14);
    public bool NearExpiry(int days) => Expires is { } end && end - At <= TimeSpan.FromDays(days);
    public string State => !Up ? "Down" : Slow ? "Slow" : "Healthy";
}

record ServiceRules(string Group = "", int SlowAfterMs = 1000, int TimeoutSeconds = 10, int AlertAfter = 1,
    int CertificateDays = 14)
{
    public string? Validate()
    {
        if (Group is null || Group.Length > 32 || Group.Any(char.IsControl) || Group != Group.Trim())
            return "Enter a group up to 32 characters or leave it blank.";
        if (Group.Equals("All groups", StringComparison.OrdinalIgnoreCase) ||
            Group.Equals("Ungrouped", StringComparison.OrdinalIgnoreCase))
            return "Choose a different group name or leave it blank for Ungrouped.";
        if (TimeoutSeconds is < 1 or > 60) return "Enter a timeout from 1 to 60 seconds.";
        if (SlowAfterMs < 1 || SlowAfterMs >= TimeoutSeconds * 1000)
            return "Enter a positive slow threshold in milliseconds below the timeout.";
        if (AlertAfter is < 1 or > 10) return "Choose 1 to 10 consecutive failures before an alert.";
        if (CertificateDays is not (7 or 14 or 30 or 60)) return "Choose 7, 14, 30 or 60 certificate warning days.";
        return null;
    }
}

record ServiceOutage(DateTimeOffset FirstFailure, int Failures, bool Announced, DateTimeOffset? LastSuccess = null);

record MonitoredService(string Name, string Url, bool Paused, ServiceReading[] History)
{
    public ServiceRules Rules { get; init; } = new();
    public ServiceOutage? Outage { get; init; }
    public Incident[] Incidents { get; init; } = [];
    public ServiceHour[] Hours { get; init; } = [];
    public DateTimeOffset? WarnedExpiry { get; init; }
    public ServiceReading? Latest => History.LastOrDefault();
    public string State => Paused ? "Paused" : Latest?.State ?? "Pending";
    public string GroupName => Rules.Group.Length == 0 ? "Ungrouped" : Rules.Group;
}

record MonitorOptions(MonitoredService[] Services, int Minutes = 5, bool Alerts = false,
    MaintenanceWindow? Maintenance = null)
{
    public MaintenanceEntry[] MaintenanceLog { get; init; } = [];
    public int RetentionDays { get; init; }
}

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

    public static async Task<ServiceReading> Check(Uri endpoint, CancellationToken stop, int timeoutSeconds = 10,
        WebInspection? inspection = null)
    {
        DateTimeOffset? expiry = null;
        // A fresh connection gives each check the current leaf certificate, even after renewal.
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            ServerCertificateCustomValidationCallback = (_, certificate, chain, errors) =>
            {
                expiry = certificate?.NotAfter.ToUniversalTime();
                inspection?.Certificate(chain, errors);
                return errors == SslPolicyErrors.None;
            }
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        var timer = Stopwatch.StartNew();
        var (result, status) = await Request(client, endpoint, stop, inspection);
        return new(DateTimeOffset.UtcNow, result, status, timer.ElapsedMilliseconds, expiry)
            { Inspection = inspection?.Results ?? [] };
    }

    internal static async Task<(string Result, int? Status)> Request(HttpClient client, Uri endpoint, CancellationToken stop,
        WebInspection? inspection = null)
    {
        try
        {
            using var response = await client.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, stop);
            inspection?.Headers(response);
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
    readonly Func<Uri, CancellationToken, Task<ServiceReading>>? probe;
    readonly CancellationToken stop;
    readonly Dictionary<string, CancellationTokenSource> pending = new(StringComparer.Ordinal);
    readonly SemaphoreSlim slots = new(4);
    public MonitorOptions Options { get; private set; } = new([]);
    public string? Warning => file.Warning;
    public DateTimeOffset? MutedUntil { get; private set; }
    public bool ManualMute => MutedUntil > DateTimeOffset.UtcNow;
    public bool ScheduledMute => Options.Maintenance?.Contains(TimeOnly.FromDateTime(DateTime.Now)) == true;
    public bool Muted => ManualMute || ScheduledMute;
    public void Schedule(MaintenanceWindow? window)
    {
        if (window != null && window.Start == window.End) throw new ArgumentException("Choose different times.");
        Save(Options with { Maintenance = window, MaintenanceLog = Log(window == null ?
            "Daily schedule cleared" : $"Daily schedule set {window.Start:HH:mm} – {window.End:HH:mm} local") });
    }
    MaintenanceEntry[] Log(string text) =>
        [new(DateTimeOffset.UtcNow, text), .. Options.MaintenanceLog.Take(99)];

    public bool UpdateNote(string url, DateTimeOffset start, string note)
    {
        if (note.Length > 500 || Current(url) is not { } s || !s.Incidents.Any(i => i.Start == start)) return false;
        Replace(s, s with { Incidents = s.Incidents.Select(i => i.Start == start ? i with { Note = note } : i).ToArray() });
        return Warning == null;
    }
    public void SetMaintenance(bool mute)
    {
        MutedUntil = mute ? DateTimeOffset.UtcNow.AddHours(1) : null;
        Save(Options with { MaintenanceLog = Log(mute ? "Manual mute for one hour" : "Manual mute ended") });
    }

    public bool ClearReadings()
    {
        if (Checking || file.Warning != null && Options.Services.Length == 0) return false;
        if (Options.Services.Length == 0 && Options.MaintenanceLog.Length == 0) return true;
        Save(Options with { MaintenanceLog = [], Services = Options.Services.Select(s => s with
            { History = [], Hours = [], Incidents = [], Outage = null, WarnedExpiry = null }).ToArray() });
        return Warning == null;
    }

    public bool Checking => pending.Count > 0;
    public bool IsChecking(string url) => pending.ContainsKey(url);
    public event Action? Changed;
    public event Action<ActivityItem>? Alert;
    public event Action<bool>? CheckCompleted;

    public ServiceMonitor(string folder, CancellationToken stop,
        Func<Uri, CancellationToken, Task<ServiceReading>>? probe = null)
    {
        this.stop = stop;
        this.probe = probe;
        file = new(folder, "service-monitor.json");
        if (file.Read() is not { Services.Length: <= 32, Minutes: 1 or 5 or 15 } saved) return;
        Options = saved with { Maintenance = saved.Maintenance is { } m && m.Start != m.End ? m : null,
            MaintenanceLog = (saved.MaintenanceLog ?? []).Where(e => e is { Event.Length: <= 120 }).Take(100).ToArray(),
            Services = saved.Services.Where(s =>
            s is { Name.Length: > 0 and <= 48, History.Length: <= 60 } && ServiceProbe.Endpoint(s.Url) != null &&
            s.History.All(r => r is { Result.Length: > 0 } && r.At < DateTimeOffset.MaxValue.AddDays(-14)))
            .DistinctBy(s => s.Url).Select(s =>
            {
                if (s.Rules == null || s.Rules.Validate() != null) s = s with { Rules = new() };
                var hours = s.Hours is { Length: > 0 and <= 720 } && s.Hours.All(h => h is { Count: > 0 } &&
                    h.Success >= 0 && h.Success <= h.Count && h.Responses >= 0 && h.Responses <= h.Count)
                    ? s.Hours : ServiceHour.FromHistory(s.History);
                s = s with { Hours = hours, Incidents = (s.Incidents ?? [])
                    .Where(i => i is { Note.Length: <= 500, Reason.Length: <= 200, Failures: > 0 }).Take(100).ToArray() };
                // Older profiles stored only the readings and alerted on the first failure.
                if (s.Latest is { Up: false } && s.Outage == null)
                {
                    int first = Array.FindLastIndex(s.History, r => r.Up) + 1;
                    s = s with { Outage = new(s.History[first].At, s.History.Length - first, saved.Alerts) };
                }
                return s;
            }).ToArray() };
        if (Options.RetentionDays is not (0 or 1 or 7 or 30)) Options = Options with { RetentionDays = 0 };
        Prune();
    }

    public void Retain(int days)
    {
        if (days is not (0 or 1 or 7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        Save(Options with { RetentionDays = days });
    }

    internal static MonitorOptions Trim(MonitorOptions options, DateTimeOffset now)
    {
        if (options.RetentionDays is not (1 or 7 or 30)) return options with { RetentionDays = 0 };
        var cutoff = now.AddDays(-options.RetentionDays);
        var hour = ServiceHour.Index(cutoff);
        var services = options.Services.Select(s =>
        {
            if (s.History.All(r => r.At > cutoff) && s.Hours.All(h => h.Hour > hour) &&
                s.Incidents.All(i => i.End == null || i.End > cutoff)) return s;
            return s with
            {
                History = s.History.Where(r => r.At > cutoff).ToArray(),
                Hours = s.Hours.Where(h => h.Hour > hour).ToArray(),
                Incidents = s.Incidents.Where(i => i.End == null || i.End > cutoff).ToArray(),
                WarnedExpiry = s.Latest?.At > cutoff ? s.WarnedExpiry : null
            };
        }).ToArray();
        return options with { Services = services, MaintenanceLog = options.MaintenanceLog.Where(m => m.At > cutoff).ToArray() };
    }

    public void Prune()
    {
        if (Options.RetentionDays == 0 || Checking) return;
        var next = Trim(Options, DateTimeOffset.UtcNow);
        if (!next.Services.SequenceEqual(Options.Services) || next.MaintenanceLog.Length != Options.MaintenanceLog.Length)
            Save(next);
    }

    void Save(MonitorOptions next)
    {
        Options = next.RetentionDays == 0 ? next : Trim(next, DateTimeOffset.UtcNow);
        file.Save(Options);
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

    public string? SetRules(MonitoredService service, ServiceRules rules)
    {
        if (rules.Validate() is { } error) return error;
        if (Current(service.Url) is not { } current) return "This service is no longer monitored.";
        Replace(current, current with { Rules = rules });
        return null;
    }

    public string? Add(string name, string url, ServiceRules? rules = null)
    {
        rules ??= new();
        if (rules.Validate() is { } invalid) return invalid;
        name = name.Trim();
        if (NameError(name) is { } error) return error;
        if (ServiceProbe.Endpoint(url.Trim()) is not { } uri)
            return "Use an HTTP or HTTPS URL without credentials, query parameters or a fragment.";
        if (Options.Services.Length >= 32) return "You can monitor up to 32 services.";
        if (Options.Services.Any(s => s.Url == uri.AbsoluteUri)) return "That endpoint is already monitored.";
        var service = new MonitoredService(name, uri.AbsoluteUri, false, []) { Rules = rules };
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

    public Task CheckAll() => CheckBatch(Options.Services);
    public Task CheckFailed() => CheckBatch(Options.Services.Where(s => s.State == "Down"));

    record PendingFailure(string Url, ServiceOutage Outage, ActivityItem Notice);

    // Coalesce transport failures within a single sweep. HTTP and certificate alerts stay independent.
    async Task CheckBatch(IEnumerable<MonitoredService> services)
    {
        var failures = new List<PendingFailure>();
        await Task.WhenAll(services.Select(s => Check(s, failures)));
        if (Muted || !Options.Alerts || stop.IsCancellationRequested) return;
        // A newer check or a re-added service may have superseded the queued reading.
        failures.RemoveAll(f => !ReferenceEquals(Current(f.Url)?.Outage, f.Outage));
        if (failures.Count == 0) return;
        var announced = failures.Select(f => f.Url).ToHashSet();
        Save(Options with { Services = Options.Services.Select(s => announced.Contains(s.Url)
            ? s with { Outage = s.Outage! with { Announced = true } } : s).ToArray() });
        if (failures.Select(f => new Uri(f.Url).IdnHost).Distinct().Count() > 1)
            Alert?.Invoke(new("Possible connection problem",
                $"{failures.Count} services could not be reached. Check your network or VPN in Network Diagnostics.",
                DateTimeOffset.UtcNow, true));
        else foreach (var failure in failures) Alert?.Invoke(failure.Notice);
    }

    public Task CheckOne(string url) => Current(url) is { } service ? Check(service) : Task.CompletedTask;

    async Task Check(MonitoredService service, List<PendingFailure>? batch = null)
    {
        if (stop.IsCancellationRequested || service.Paused || pending.ContainsKey(service.Url)) return;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        pending.Add(service.Url, cancel);
        Changed?.Invoke();
        ServiceReading result;
        try
        {
            await slots.WaitAsync(cancel.Token);
            try
            {
                // A slot can be granted just before a queued service is paused or removed.
                cancel.Token.ThrowIfCancellationRequested();
                var rules = Current(service.Url)!.Rules;
                var endpoint = new Uri(service.Url);
                result = probe == null ? await ServiceProbe.Check(endpoint, cancel.Token, rules.TimeoutSeconds)
                    : await probe(endpoint, cancel.Token);
                result = result with { SlowAfterMs = rules.SlowAfterMs };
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
        Record(current, result, batch);
        CheckCompleted?.Invoke(result.Up);
    }

    void Record(MonitoredService service, ServiceReading result, List<PendingFailure>? batch)
    {
        // Track the incident separately so truncating the chart never repeats an alert.
        var previous = service.Outage;
        var failures = (previous?.Failures ?? 0) + 1;
        bool down = !result.Up && !Muted && Options.Alerts && previous?.Announced != true && failures >= service.Rules.AlertAfter;
        bool defer = down && batch != null && result.Result is "DNS failure" or "Connection failed" or "Timeout";
        ServiceOutage? outage = result.Up ? null : new(previous?.FirstFailure ?? result.At, failures,
            (down && !defer) || previous?.Announced == true, previous?.LastSuccess ?? service.History.LastOrDefault(r => r.Up)?.At);
        bool near = result.NearExpiry(service.Rules.CertificateDays);
        bool expiring = near && result.Expires != service.WarnedExpiry;
        Replace(service, service with { History = [.. service.History.TakeLast(59), result], Outage = outage,
            Hours = ServiceHour.Add(service.Hours, result),
            Incidents = Incident.Observe(service, result, Muted),
            WarnedExpiry = near && Options.Alerts && !Muted ? result.Expires : service.WarnedExpiry });
        if (!Options.Alerts || Muted) return;
        bool recovered = result.Up && previous?.Announced == true;
        if (!down && !recovered && !expiring) return;

        var title = down ? "Service down" : recovered ? "Service recovered" : "Certificate expiring";
        var group = service.Rules.Group.Length > 0 ? $" · {service.Rules.Group}" : "";
        string detail = "";
        if (down)
        {
            detail = failures == 1 ? " · 1 failure" : $" · {failures} consecutive failures";
            if (outage?.LastSuccess is { } last)
                detail += $" · Last OK {last.LocalDateTime:g}";
        }
        else if (recovered)
        {
            var elapsed = result.At - previous!.FirstFailure;
            detail = $" · {result.Milliseconds} ms";
            // Pauses and time away from the app can occur between observations.
            if (elapsed >= TimeSpan.Zero)
                detail += $" · {(elapsed.TotalMinutes < 1 ? "<1" : Math.Floor(elapsed.TotalMinutes).ToString())} min since first failure";
        }
        var expiry = near ? $" · Certificate expires {result.Expires:yyyy-MM-dd}" : "";
        var notice = new ActivityItem(title, $"{service.Name}{group} · {result.Result}{detail}{expiry}",
            result.At, !result.Up || near);
        if (defer) batch!.Add(new(service.Url, outage!, notice));
        else Alert?.Invoke(notice);
    }
}
