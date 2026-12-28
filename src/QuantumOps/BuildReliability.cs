namespace QuantumOps;

record BuildReliability(BuildStatistics Recent, BuildStatistics Earlier, string[] Repeated)
{
    public static BuildReliability For(Build selected, IEnumerable<Build> history)
    {
        var sample = history.Where(b => b.Platform == selected.Platform && b.BuildProfile == selected.BuildProfile
                && b.CreatedAt <= selected.CreatedAt && b.Status is "FINISHED" or "ERRORED")
            .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id == selected.Id)
            .ThenBy(b => b.Id, StringComparer.Ordinal).DistinctBy(b => b.Id).Take(20).ToArray();
        var recent = sample.Take(10).ToArray();
        var repeated = recent.Where(b => b.Status == "ERRORED" && !string.IsNullOrWhiteSpace(b.ErrorCode))
            .GroupBy(b => b.ErrorCode).Where(g => g.Count() > 1)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} × {g.Count()}").ToArray();
        return new(BuildStatistics.From(recent), BuildStatistics.From(sample.Skip(10)), repeated);
    }

    public string Summary()
    {
        if (Recent.Decided == 0) return "No completed attempts for this platform and profile yet.";
        var score = $"Reliability {BuildStatistics.Rate(Recent.SuccessRate)} · {Recent.Succeeded}/{Recent.Decided} succeeded";
        var rate = $"Failures {BuildStatistics.Rate(Recent.FailureRate)}";
        var timing = $"Median {BuildStatistics.Duration(Recent.MedianMs)} ({Recent.Timed} timed)";
        if (Earlier.Decided > 0)
        {
            rate += $" ({Recent.FailureRate - Earlier.FailureRate:+0.#;-0.#;0} pp vs prior {Earlier.Decided})";
            if (Recent.MedianMs is double now && Earlier.MedianMs is double prior)
                timing += $" ({(now / prior - 1) * 100:+0.#;-0.#;0}% vs {BuildStatistics.Duration(prior)})";
        }
        var codes = Repeated.Length > 0 ? $"\nRecurring failures · {string.Join(", ", Repeated)}" : "";
        return $"{score} · {rate}\n{timing}{codes}";
    }
}
