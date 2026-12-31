using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BuildFinch;

record WatchValue(string Check, string Status, string? Fingerprint);
record WatchSample(DateTimeOffset At, WatchValue[] Values, DateTimeOffset? Certificate, DateTimeOffset? Registration)
{
    public static WatchSample Create(DomainScan scan, DateTimeOffset now)
    {
        DateTimeOffset? Date(string label) => DateTimeOffset.TryParse(scan.Findings.FirstOrDefault(
            f => f.Check == label)?.Comparison, out var d) ? d : null;
        var values = scan.Findings.Where(f => f.Records != null || f.Section == "Email" ||
            f.Check is "TLS certificate" or "Registration").Select(f =>
        {
            var source = f.Check switch { "SPF" => "TXT", "DKIM" => "DKIM TXT", "DMARC" => "DMARC TXT", _ => null };
            var related = scan.Findings.FirstOrDefault(r => r.Check == source)?.Records;
            var data = f.Records != null ? JsonSerializer.Serialize(f.Records.Select(r => r.Value).Order(StringComparer.Ordinal)) :
                f.Comparison ?? f.Detail;
            if (related != null)
                data += JsonSerializer.Serialize(related.Where(r => f.Check != "SPF" || r.Value.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase))
                    .Select(r => r.Value).Order(StringComparer.Ordinal));
            return new WatchValue(f.Check, f.Status, f.Level == FindingLevel.Unavailable ? null :
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data))));
        });
        return new(now, values.ToArray(), Date("TLS certificate"), Date("Registration"));
    }

    public string[] Changes(IEnumerable<WatchSample> history)
    {
        var changes = new List<string>();
        foreach (var value in Values)
        {
            var before = history.SelectMany(s => s.Values).FirstOrDefault(v => v.Check == value.Check && v.Fingerprint != null);
            if (before == null || value.Fingerprint == null) continue;
            if (before.Status != value.Status) changes.Add($"{value.Check} · {before.Status} → {value.Status}");
            else if (before.Fingerprint != value.Fingerprint) changes.Add($"{value.Check} · changed");
        }
        return changes.ToArray();
    }
}

record DomainWatch(string Host, string Selector, int Hours, int Days, bool Registry, bool Alerts,
    bool Paused, WatchSample[] History)
{
    public bool Valid => Host != null && DomainInput.Host(Host) == Host && !IPAddress.TryParse(Host, out _) &&
        Selector != null && DomainInput.Selector(Host, Selector) && Hours is 1 or 6 or 24 && Days is 1 or 7 or 30 &&
        History is { Length: <= 720 } && History.All(s => s?.Values is { Length: <= 64 } && s.Values.All(v => v != null));
    public DomainWatch Trim(DateTimeOffset now) => this with
        { History = History.Where(s => s.At > now.AddDays(-Days)).Take(720).ToArray() };
}

sealed class DomainWatches
{
    readonly LocalFile<DomainWatch[]> file;
    readonly DomainHealth engine;
    readonly CancellationToken stop;
    public DomainWatch[] Items { get; private set; }
    public bool Busy { get; private set; }
    string? failure;
    DateTimeOffset retry;
    public string? Warning => file.Warning ?? failure;
    public event Action? Changed;
    public event Action<ActivityItem>? Notify;
    public event Action<bool>? CheckCompleted;

    public DomainWatches(string folder, DomainHealth engine, CancellationToken stop)
    {
        this.engine = engine;
        this.stop = stop;
        file = new(folder, "domain-watches.json");
        Items = (file.Read() ?? []).Where(w => w is { Valid: true }).DistinctBy(w => w.Host).Take(16).ToArray();
        Prune(DateTimeOffset.UtcNow);
    }

    bool Save(DomainWatch[] next)
    {
        bool ok = file.Save(next);
        if (ok) Items = next;
        Changed?.Invoke();
        return ok;
    }
    public bool Put(DomainWatch item) => !Busy && item.Valid &&
        (Items.Length < 16 || Items.Any(w => w.Host == item.Host)) &&
        Save([item.Trim(DateTimeOffset.UtcNow), .. Items.Where(w => w.Host != item.Host)]);
    public bool Remove(string host) => !Busy && Save(Items.Where(w => w.Host != host).ToArray());
    public bool Clear() => !Busy && (Items.Length == 0 && Warning == null ||
        Save(Items.Select(w => w with { History = [] }).ToArray()));

    void Prune(DateTimeOffset now)
    {
        if (Items.Any(w => w.History.Any(s => s.At <= now.AddDays(-w.Days))))
            Save(Items.Select(w => w.Trim(now)).ToArray());
    }

    public TimeSpan? NextDelay(DateTimeOffset now)
    {
        if (Busy || stop.IsCancellationRequested) return null;
        TimeSpan? delay = null;
        void Include(TimeSpan value)
        {
            if (delay == null || value < delay) delay = value;
        }
        foreach (var watch in Items)
        {
            if (!watch.Paused)
                Include(watch.History.Length == 0 ? TimeSpan.Zero :
                    watch.History[0].At - now + TimeSpan.FromHours(watch.Hours));
            if (watch.History.Length != 0)
                Include(watch.History[^1].At - now + TimeSpan.FromDays(watch.Days));
        }
        if (delay == null) return null;
        // Re-evaluate after sleep or clock changes without polling every minute.
        return TimeSpan.FromSeconds(Math.Clamp(Math.Max((retry - now).TotalSeconds, delay.Value.TotalSeconds), 60, 3600));
    }

    public async Task Run(string? manual = null)
    {
        if (Busy || stop.IsCancellationRequested || manual == null && DateTimeOffset.UtcNow < retry) return;
        Prune(DateTimeOffset.UtcNow);
        var due = Items.Where(w => manual != null ? w.Host == manual :
            !w.Paused && (w.History.Length == 0 || w.History[0].At <= DateTimeOffset.UtcNow.AddHours(-w.Hours))).ToArray();
        if (due.Length == 0) return;
        failure = null;
        Busy = true;
        Changed?.Invoke();
        try
        {
            foreach (var w in due)
            {
                var scan = await Task.Run(() => engine.Run(w.Host, w.Selector, false, stop,
                    options: new(Registration: w.Registry)), stop);
                stop.ThrowIfCancellationRequested();
                var sample = WatchSample.Create(scan, DateTimeOffset.UtcNow);
                var next = (w with { History = [sample, .. w.History] }).Trim(sample.At);
                if (!Save(Items.Select(x => x == w ? next : x).ToArray()))
                {
                    // A later successful write clears the file warning, but this sample is still missing.
                    failure ??= file.Warning;
                    continue;
                }
                if (!w.Alerts) continue;
                var changes = sample.Changes(w.History).ToList();
                void Expiry(string name, DateTimeOffset? date, Func<WatchSample, DateTimeOffset?> previous)
                {
                    if (date <= sample.At.AddDays(30) && !w.History.Any(s => previous(s) == date && s.At > sample.At.AddDays(-1)))
                        changes.Add($"{name} · {date:yyyy-MM-dd}");
                }
                Expiry("TLS", sample.Certificate, s => s.Certificate);
                Expiry("Registration", sample.Registration, s => s.Registration);
                if (changes.Count > 0) Notify?.Invoke(new("Domain watch", w.Host + " · " + string.Join(", ", changes), sample.At, true));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception) { failure = "Scheduled check failed. Check connectivity and retry."; }
        finally
        {
            retry = Warning == null ? default : DateTimeOffset.UtcNow.AddHours(1);
            Busy = false;
            if (!stop.IsCancellationRequested) CheckCompleted?.Invoke(Warning == null);
            Changed?.Invoke();
        }
    }
}
