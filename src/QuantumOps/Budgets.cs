using System.Globalization;

namespace QuantumOps;

record MonthlyBudget(string AccountId, string Owner, string? ProjectId, decimal Limit, int[] Thresholds)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(Owner) &&
        (ProjectId == null || Guid.TryParseExact(ProjectId, "D", out _)) && Limit is > 0 and <= 1000000000 &&
        decimal.Round(Limit, 2) == Limit && Thresholds is { Length: > 0 and <= 10 } &&
        Thresholds.All(t => t is > 0 and <= 100) && Thresholds.Distinct().Count() == Thresholds.Length;
    internal static MonthlyBudget? Parse(CostReport report, string? project, string? amount, string? thresholds)
    {
        if (!decimal.TryParse(amount?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;
        var levels = (thresholds ?? "").Split(',', StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).Order().ToArray();
        var budget = new MonthlyBudget(report.AccountId, report.Owner, project, value, levels);
        return budget.Valid ? budget : null;
    }
}

record BudgetNotice(string Account, string? Project, DateTimeOffset Month, int Percent, bool Forecast);
record BudgetState(MonthlyBudget[] Rules, BudgetNotice[] Sent);

sealed class BudgetBook
{
    readonly LocalFile<BudgetState> file;
    BudgetState state;
    public string? Warning => file.Warning;
    public BudgetBook(string folder)
    {
        file = new(folder, "budgets.json");
        var saved = file.Read();
        state = saved is { Rules: not null, Sent: not null } && saved.Rules.All(r => r?.Valid == true) &&
            saved.Sent.All(n => n != null) ? saved : new([], []);
    }

    public bool Watches(string? owner) => state.Rules.Any(r => r.Owner == owner);
    public MonthlyBudget? Find(string account, string? project) =>
        state.Rules.FirstOrDefault(r => r.AccountId == account && r.ProjectId == project);

    public bool Set(string account, string? project, MonthlyBudget? rule)
    {
        if (rule != null && (!rule.Valid || rule.ProjectId != project || rule.AccountId != account))
            throw new ArgumentException("Invalid monthly budget.");
        var rules = state.Rules.Where(r => r.AccountId != account || r.ProjectId != project).ToList();
        if (rule != null) rules.Add(rule);
        var next = state with { Rules = rules.ToArray() };
        if (!file.Save(next)) return false;
        state = next;
        return true;
    }

    public List<ActivityItem> Evaluate(CostReport report)
    {
        var sent = state.Sent.Where(n => n.Month >= report.Month.AddMonths(-1)).ToHashSet();
        List<ActivityItem> items = [];
        foreach (var rule in state.Rules.Where(r => r.AccountId == report.AccountId))
        {
            var project = report.Projects.FirstOrDefault(p => p.Id == rule.ProjectId);
            if (rule.ProjectId != null && project == null) continue;
            var summary = report.Summary(rule.ProjectId);
            if (summary.Total is not decimal total) continue;
            foreach (var percent in rule.Thresholds.Order())
            {
                var amount = rule.Limit * percent / 100m;
                var reached = new BudgetNotice(report.AccountId, rule.ProjectId, report.Month, percent, false);
                if (sent.Contains(reached)) continue;
                var forecast = total < amount;
                if (forecast && !(summary.Forecast >= amount)) continue;
                if (!sent.Add(reached with { Forecast = forecast })) continue;
                // Activity history can be read offline. Do not persist usage amounts or limits there.
                var name = project?.Slug ?? "@" + report.Owner;
                items.Add(new(forecast ? "Budget forecast" : "Budget threshold reached",
                    $"{name} · {percent}% of monthly budget {(forecast ? "projected by month end" : "reached in estimated usage")}",
                    report.AsOf, !forecast && percent == 100));
            }
        }
        if (items.Count == 0) return items;
        var next = state with { Sent = sent.ToArray() };
        if (!file.Save(next)) return [];
        state = next;
        return items;
    }
}
