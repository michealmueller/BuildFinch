using System.Globalization;

namespace BuildFinch;

// Use local calendar dates for grouping, but durations are elapsed time.
sealed record BuildStatistics(int Total, int Succeeded, int Failed, int Canceled, int Running,
    int Timed, double? MedianMs, double? P90Ms, int Queued, double? MeanQueueMs, double? MeanElapsedMs, int ElapsedSamples)
{
    public int Decided => Succeeded + Failed;
    public double? SuccessRate => Decided == 0 ? null : 100d * Succeeded / Decided;
    public double? FailureRate => Decided == 0 ? null : 100d * Failed / Decided;

    public static BuildStatistics From(IEnumerable<Build> builds)
    {
        var all = builds.ToArray();
        var finished = all.Where(b => b.Status == "FINISHED").ToArray();
        var times = finished.Where(b => b.BuildDurationMs > 0)
            .Select(b => (double)b.BuildDurationMs!.Value).Order().ToArray();
        var queues = finished.Where(b => b.QueueDurationMs >= 0).Select(b => (double?)b.QueueDurationMs).ToArray();
        var elapsed = finished.Where(b => b.CompletedAt >= b.CreatedAt)
            .Select(b => (b.CompletedAt - b.CreatedAt)?.TotalMilliseconds).ToArray();
        var n = times.Length;
        return new(all.Length, finished.Length, all.Count(b => b.Status == "ERRORED"),
            all.Count(b => b.Status == "CANCELED"), all.Count(b => ActivityFeed.Running(b.Status)),
            n, n == 0 ? null : (times[(n - 1) / 2] + times[n / 2]) / 2,
            n == 0 ? null : times[(int)Math.Ceiling(n * 0.9) - 1], queues.Length, queues.Average(), elapsed.Average(), elapsed.Length);
    }

    public static string Duration(double? ms)
    {
        if (ms is not >= 0) return "—";
        if (ms == 0) return "0s";
        if (ms < 1000) return "<1s";
        var time = TimeSpan.FromSeconds(Math.Round(ms.Value / 1000));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m" :
            time.TotalMinutes >= 1 ? $"{time.Minutes}m {time.Seconds}s" : $"{time.Seconds}s";
    }

    public static string Rate(double? percent) =>
        percent?.ToString("0.#'%'", CultureInfo.InvariantCulture) ?? "—";
}

sealed record TrendBucket(DateOnly Start, DateOnly End, BuildStatistics Stats)
{
    public string Label => Start == End ? $"{Start:MMM d}" : $"{Start:MMM d} – {End:MMM d}";
}

sealed record AnalyticsSnapshot(DateOnly Start, DateOnly End, BuildStatistics Current, BuildStatistics? Previous,
    TrendBucket[] Trend, Build[] Failures, (string Name, BuildStatistics Stats)[] Profiles)
{
    internal static DateOnly Day(Build build) => DateOnly.FromDateTime(build.CreatedAt.LocalDateTime);

    public static AnalyticsSnapshot Create(IEnumerable<Build> source, DateTimeOffset now, int days,
        string? platform = null, string? environment = null, bool complete = true)
    {
        if (days is not (7 or 30 or 90)) throw new ArgumentOutOfRangeException(nameof(days));
        var end = DateOnly.FromDateTime(now.LocalDateTime);
        var start = end.AddDays(1 - days);
        var previousStart = start.AddDays(-days);
        var rows = source.DistinctBy(b => b.Id)
            .Where(b => b.CreatedAt <= now && Day(b) >= previousStart &&
                (platform == null || b.PlatformName == platform) &&
                (environment == null || b.EnvironmentName == environment)).ToArray();
        var current = rows.Where(b => Day(b) >= start).ToArray();
        var previous = complete ? BuildStatistics.From(rows.Where(b => Day(b) < start)) : null;
        var width = days == 90 ? 3 : 1;
        var buckets = current.ToLookup(b => (Day(b).DayNumber - start.DayNumber) / width);
        var trend = Enumerable.Range(0, days / width).Select(i =>
            new TrendBucket(start.AddDays(i * width), start.AddDays((i + 1) * width - 1),
                BuildStatistics.From(buckets[i]))).ToArray();
        var profiles = current.GroupBy(b => (b.PlatformName, b.BuildProfile))
            .Select(g => (Name: $"{g.Key.PlatformName} · {g.Key.BuildProfile ?? "Unknown"}", Stats: BuildStatistics.From(g)))
            .OrderByDescending(g => g.Stats.Failed).ThenByDescending(g => g.Stats.Total).ThenBy(g => g.Name).ToArray();
        return new(start, end, BuildStatistics.From(current), previous, trend,
            current.Where(b => b.Status == "ERRORED").OrderByDescending(b => b.CreatedAt).ToArray(), profiles);
    }
}

// Fetch older pages independently so opening analytics cannot change the Builds
// list, trigger notifications, or expand the ordinary refresh workload.
sealed record AnalyticsHistory(Build[] Rows, int NextOffset, bool HasMore)
{
    public bool Covers(DateOnly firstDay) => !HasMore || Rows.Any(b => AnalyticsSnapshot.Day(b) < firstDay);

    public async Task<AnalyticsHistory> Extend(BuildsClient client, string project, DateOnly firstDay,
        CancellationToken token)
    {
        var history = this;
        for (int i = 0; i < 5 && !history.Covers(firstDay); i++)
        {
            token.ThrowIfCancellationRequested();
            var page = await client.List(project, history.NextOffset, token);
            token.ThrowIfCancellationRequested();
            var all = history.Rows.Concat(page.Builds).DistinctBy(b => b.Id).ToArray();
            if (page.Builds.Length > 0 && all.Length == history.Rows.Length)
                throw new InvalidDataException("Expo returned a repeated build page.");
            history = new(all, history.NextOffset + page.Builds.Length, page.Builds.Length == 20);
        }
        return history;
    }
}
