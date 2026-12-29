using System.Globalization;
using System.Text.Json.Serialization;

namespace BuildFinch;

// The billing pipeline supplies cents and quantities per worker class, not invoices per build.
record UsageMetric(string MetricKey, [property: JsonRequired] decimal Quantity,
    [property: JsonRequired] decimal CostCents, bool? IsPriced)
{
    public bool Valid => IsPriced == true && Quantity >= 0 && CostCents >= 0 && (Quantity > 0 || CostCents == 0);
}
record BuildLimits(decimal? BuildCreditCents);
record BillingUsage(DateTimeOffset BillingPeriodStart, DateTimeOffset BillingPeriodEnd, DateTimeOffset UpdatedAt,
    BuildLimits? Limits, UsageMetric[] Metrics)
{
    public bool Contains(DateTimeOffset when) => BillingPeriodStart <= when && when < BillingPeriodEnd;
    internal UsageMetric[] Workers => Metrics.Where(m => m.MetricKey.StartsWith("BUILD_", StringComparison.Ordinal)).ToArray();
    public decimal? Gross => Workers is { Length: > 0 } rows && rows.All(m => m.Valid) &&
        rows.Select(x => x.MetricKey).Distinct().Count() == rows.Length ? rows.Sum(x => x.CostCents) / 100m : null;
    public decimal? Remaining => Limits?.BuildCreditCents is decimal credit && credit >= 0 && Gross is decimal used
        ? Math.Max(0, credit / 100m - used) : null;
    public decimal? UnitPrice(string platform, string size)
    {
        var rows = Workers.Where(m => m.MetricKey == $"BUILD_{platform}_{size}").ToArray();
        return rows is [var m] && m.Valid && m.Quantity > 0 ? m.CostCents / 100m / m.Quantity : null;
    }
}

record RetrySource(string Id);
record CostBuild(string Id, string Platform, string Status, string? BuildProfile, DateTimeOffset CreatedAt,
    DateTimeOffset? WorkerStartedAt, string? ResourceClassDisplayName, RetrySource? ParentBuild)
{
    public string Worker => ResourceClassDisplayName?.Trim().Split(' ').Last().ToUpperInvariant() switch
    {
        "MEDIUM" => "MEDIUM", "LARGE" => "LARGE", _ => "UNKNOWN"
    };
    public bool Started => WorkerStartedAt != null;
    public bool Decided => Status is "FINISHED" or "ERRORED" or "CANCELED";
    public DateTimeOffset When => WorkerStartedAt ?? CreatedAt;
}
record CostProject(string Id, string Slug, CostBuild[] Builds, bool Complete);
record CostLine(string ProjectId, string Slug, CostBuild Build, decimal? Amount, Uri Link)
{
    public string Platform => Build.Platform == "IOS" ? "iOS" : Build.Platform == "ANDROID" ? "Android" : Build.Platform;
    public string Profile => string.IsNullOrWhiteSpace(Build.BuildProfile) ? "Unspecified" : Build.BuildProfile;
    public string Worker => Build.ResourceClassDisplayName ?? "Unknown";
    public bool Failed => Build.Status == "ERRORED";
    public bool Retry => Build.ParentBuild != null;
}

record CostReport(string AccountId, string Owner, string ActiveId, DateTimeOffset AsOf,
    DateTimeOffset Start, DateTimeOffset End, BillingUsage[] Usage, decimal? Overage,
    CostProject[] Projects, bool AllProjects, bool CanViewPayments = false)
{
    public BillingUsage? Current => Usage.FirstOrDefault(u => u.Contains(AsOf) && u.BillingPeriodStart == Start && u.BillingPeriodEnd == End);
    public DateTimeOffset Month => new(AsOf.UtcDateTime.Year, AsOf.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);

    public CostSummary Summary(string? id)
    {
        var projects = Projects.Where(p => id == null || p.Id == id).ToArray();
        var complete = projects.Length > 0 && (id != null || AllProjects) && projects.All(p => p.Complete);
        var lines = new List<CostLine>();
        var seen = new HashSet<Guid>();
        var previous = Month.AddMonths(-1);
        var cut = previous + (AsOf - Month);
        if (cut >= Month) cut = Month.AddTicks(-1);
        foreach (var p in projects)
        {
            var prefix = Expo.Queries.PagePrefix(Owner, p.Slug);
            foreach (var b in p.Builds)
            {
                if (!b.Decided || b.When < previous || b.When > AsOf) continue;
                if (!Guid.TryParseExact(b.Id, "D", out var guid)) { complete = false; continue; }
                if (!seen.Add(guid)) continue;
                var usage = Usage.FirstOrDefault(u => u.Contains(b.When));
                var cost = b.Status == "CANCELED" && !b.Started ? 0m : usage?.UnitPrice(b.Platform, b.Worker);
                lines.Add(new(p.Id, p.Slug, b, cost, new Uri(prefix + guid.ToString("D"))));
            }
        }
        var current = lines.Where(l => l.Build.When >= Month).OrderByDescending(l => l.Build.When).ToArray();
        var prior = lines.Where(l => l.Build.When < Month && l.Build.When <= cut).ToArray();
        // If the pipeline has aged out, compare both sets at the current cycle's rates.
        // This is only a volume comparison. Never fill missing spend or trigger an alert with it.
        CostLine Reprice(CostLine line) => line with { Amount = line.Build.Status == "CANCELED" && !line.Build.Started
            ? 0m : Current?.UnitPrice(line.Build.Platform, line.Build.Worker) };
        var normalized = prior.Any(l => l.Amount == null) && complete && current.All(l => l.Amount != null) &&
            current.Concat(prior).All(l => Reprice(l).Amount.HasValue);
        return new(Month, AsOf, complete, current, prior, normalized ? current.Select(Reprice).ToArray() : current,
            normalized ? prior.Select(Reprice).ToArray() : prior, normalized);
    }
}

record CostGroup(string Name, int Count, decimal? Total, decimal? Change);

record CostSummary(DateTimeOffset Month, DateTimeOffset AsOf, bool HistoryComplete, CostLine[] Lines, CostLine[] Prior,
    CostLine[] ComparisonLines, CostLine[] ComparisonPrior, bool AtCurrentRates)
{
    public bool Complete => HistoryComplete && Lines.All(l => l.Amount.HasValue);
    public bool Comparable => Complete && ComparisonPrior.All(l => l.Amount.HasValue);
    public int Priced => Lines.Count(l => l.Amount.HasValue);
    public string Coverage => $"{Priced} of {Lines.Length} priced" + (HistoryComplete ? "" : " · incomplete history");
    public decimal? Total => Complete ? Lines.Sum(l => l.Amount) : null;
    public decimal? Change => Comparable ? ComparisonLines.Sum(l => l.Amount) - ComparisonPrior.Sum(l => l.Amount) : null;
    public int Succeeded => Lines.Count(l => l.Build.Status == "FINISHED");
    public decimal? PerSuccess => Succeeded == 0 ? null : Total / Succeeded;
    public decimal? Failed => Subtotal(l => l.Failed);
    public decimal? Retries => Subtotal(l => l.Retry);
    decimal? Subtotal(Func<CostLine, bool> where) =>
        HistoryComplete && Lines.Where(where).All(l => l.Amount.HasValue) ? Lines.Where(where).Sum(l => l.Amount) : null;
    public decimal? Forecast => (AsOf - Month).TotalDays >= 3 && Lines.Length > 0 && Total is decimal sum
        ? sum * (Month.AddMonths(1) - Month).Ticks / (AsOf - Month).Ticks : null;

    public CostGroup[] Groups(Func<CostLine,string> by)
    {
        var prior = ComparisonPrior.ToLookup(by);
        var comparable = Comparable;
        var current = ComparisonLines.ToLookup(by);
        var actual = Lines.ToLookup(by);
        return actual.Select(g => g.Key).Union(prior.Select(g => g.Key)).Select(key =>
        {
            var g = actual[key];
            var total = HistoryComplete && g.All(l => l.Amount.HasValue) ? g.Sum(l => l.Amount) : null;
            return new CostGroup(key, g.Count(), total,
                comparable ? current[key].Sum(l => l.Amount) - prior[key].Sum(l => l.Amount) : null);
        }).OrderByDescending(g => g.Change).ThenByDescending(g => g.Total).ThenBy(g => g.Name).ToArray();
    }

    public static string Money(decimal? value) => value?.ToString("'$'#,0.00;-'$'#,0.00", CultureInfo.InvariantCulture) ?? "—";
    public static string Delta(decimal? value) => (value > 0 ? "+" : "") + Money(value);
}
