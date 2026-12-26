namespace QuantumOps.Tests;

public class CostTests
{
    internal static readonly DateTimeOffset Month = new(2028, 2, 1, 0, 0, 0, TimeSpan.Zero);
    internal const string Project = TestProject.Id;
    internal const string Second = "22222222-3333-4444-8555-666666666666";
    internal static CostBuild Row(int i, string status = "FINISHED", bool ios = false, DateTimeOffset? at = null,
        bool retry = false, string? profile = "production")
    {
        var when = at ?? Month.AddHours(4);
        return new(new Guid(i,0,0,new byte[8]).ToString(), ios ? "IOS" : "ANDROID", status, profile, when,
            when, ios ? "M4 Pro Large" : "Linux Medium", retry ? new("prior") : null);
    }
    internal static BillingUsage Rates(DateTimeOffset start) => new(start, start.AddMonths(1), start.AddDays(1),
        new(10000), [new("BUILD_ANDROID_MEDIUM", 5, 500, true), new("BUILD_IOS_LARGE", 10, 4000, true),
            new("OTHER_SERVICE", 10, 100000, true)]);
    static CostReport Report(params CostBuild[] rows) =>
        new("org", "team", Project, Month.AddDays(10), Month, Month.AddMonths(1),
            [Rates(Month), Rates(Month.AddMonths(-1))], 2, [new(Project, "mobile", rows, true)], true);

    [Fact]
    public void AccountUsageUsesOnlyPricedBuildMetricsAndClampsCredits()
    {
        var current = Rates(Month);
        Assert.Equal(45m, current.Gross);
        Assert.Equal(55m, current.Remaining);
        Assert.Equal(0m, (current with { Limits = new(100) }).Remaining);
        Assert.Null((current with { Limits = null }).Remaining);
        Assert.Null((current with { Metrics = [] }).Gross);
        Assert.Null((current with { Metrics = [current.Metrics[0] with { IsPriced = null }] }).Gross);
        Assert.Null((current with { Metrics = [current.Metrics[0] with { CostCents = -20 }] }).Gross);
        var duplicate = current with { Metrics = [..current.Metrics, current.Metrics[0]] };
        Assert.Null(duplicate.Gross);
        Assert.Null(duplicate.UnitPrice("ANDROID", "MEDIUM"));
        Assert.Null(current.UnitPrice("ANDROID", "UNKNOWN"));
        Assert.Equal(1m, current.UnitPrice("ANDROID", "MEDIUM"));
    }

    [Fact]
    public void FailedRetryCountsOnceAndOnlyStartedCancellationsUseARate()
    {
        var failed = Row(1, "ERRORED", true, retry: true);
        var report = Report(failed, failed, Row(2), Row(3, "CANCELED") with { WorkerStartedAt = null },
            Row(4, "CANCELED"), Row(5, "IN_QUEUE"), Row(6, "IN_PROGRESS"), Row(7, at: Month.AddMonths(1)));
        var s = report.Summary(Project);
        Assert.Equal(4, s.Lines.Length);
        Assert.Equal(6m, s.Total);
        Assert.Equal(4m, s.Failed);
        Assert.Equal(4m, s.Retries);
        Assert.Equal(6m, s.PerSuccess);
        Assert.Equal(17.4m, s.Forecast);
        Assert.Equal(0m, s.Lines.Single(l => l.Build.Id == Row(3).Id).Amount);
        Assert.Equal(2, s.Groups(l => l.Worker).Length);
        Assert.Equal("https://expo.dev/accounts/team/projects/mobile/builds/" + failed.Id,
            s.Lines.Single(l => l.Retry).Link.AbsoluteUri);
        Assert.Null(Report(failed).Summary(Project).PerSuccess);
        Assert.Null(Report().Summary(Project).Forecast);
    }

    [Fact]
    public void UnknownPricesAndPartialHistorySuppressTotalsForecastsAndComparisons()
    {
        var report = Report(Row(1), Row(2) with { ResourceClassDisplayName = null });
        var partial = report.Summary(Project);
        Assert.Null(partial.Total);
        Assert.Null(partial.Change);
        Assert.Null(partial.Forecast);
        Assert.Equal(1, partial.Priced);
        Assert.Null(Assert.Single(partial.Groups(l => l.Profile)).Total);
        var limited = Report(Row(1)) with { AllProjects = false };
        Assert.Null(limited.Summary(null).Total);
        Assert.Equal(1m, limited.Summary(Project).Total);
        Assert.Null((limited with { Projects = [limited.Projects[0] with { Complete = false }] }).Summary(Project).Total);
        Assert.Null((limited with { Usage = [] }).Summary(Project).Total);
        Assert.Null(limited.Summary(Second).Total);
    }

    [Fact]
    public void ChangesMatchElapsedUtcTimeAndRankProjectsWithoutAllocatingAccountCredits()
    {
        var prior = Month.AddMonths(-1);
        var p = new CostProject(Project, "a", [Row(1, at: Month), Row(2, at: prior),
            Row(3, at: prior.AddDays(10).AddSeconds(1)), Row(4, at: prior.AddDays(10))], true);
        var report = Report() with { Projects = [p, new(Second, "b", [Row(5, ios:true, profile:"preview")], true)] };
        var s = report.Summary(null);
        Assert.Equal(5m, s.Total);
        Assert.Equal(3m, s.Change);
        Assert.False(s.AtCurrentRates);
        Assert.Equal("b", s.Groups(l => l.Slug).First().Name);
        Assert.Equal("preview", s.Groups(l => l.Profile).First().Name);
        Assert.Equal(-1m, report.Summary(Project).Change);
        Assert.Equal(4m, report.Summary(Second).Total);
        Assert.Null((report with { AsOf = Month.AddDays(2) }).Summary(null).Forecast);
        Assert.Equal(Month, (report with { AsOf = Month.ToOffset(TimeSpan.FromHours(-8)) }).Month);
    }

    [Fact]
    public void MissingHistoricalPricesNormalizeBothMonthsOnlyForChanges()
    {
        var earlier = Rates(Month.AddDays(-15));
        var current = Rates(earlier.BillingPeriodEnd);
        earlier = earlier with { Metrics = [earlier.Metrics[0] with { CostCents = 1000 }] };
        var report = Report(Row(1, at: Month.AddMonths(-1)), Row(2), Row(3)) with
        {
            AsOf = current.BillingPeriodStart.AddDays(1), Start = current.BillingPeriodStart, End = current.BillingPeriodEnd,
            Usage = [current, earlier]
        };
        var s = report.Summary(Project);
        Assert.True(s.AtCurrentRates);
        Assert.Null(s.Prior.Single().Amount);
        Assert.Equal(4m, s.Total);
        Assert.Equal(1m, s.Change);
        Assert.Equal(1m, s.Groups(l => l.Profile).Single().Change);
        Assert.Equal(4m, s.Groups(l => l.Profile).Single().Total);
    }

    [Fact]
    public void ExportIncludesMetadataQuotesTextAndLeavesMissingCostBlank()
    {
        var report = Report(Row(1, profile: " =weird,\"test\"\nvalue") with { ResourceClassDisplayName = null },
            Row(2, "ERRORED", retry: true));
        var csv = CostCsv.Export(report, Project);
        Assert.Contains("USD", csv);
        Assert.Contains("Estimated from Expo", csv);
        Assert.Contains("1 of 2 priced", csv);
        Assert.Contains("2028-02-01", csv);
        Assert.Contains("' =weird,\"\"test\"\" value", csv);
        Assert.Contains(",\"\",\"https://expo.dev", csv);
        Assert.Equal(3, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("0 of 0 priced", CostCsv.Export(Report(), null));
    }

    [Theory]
    [InlineData("", "80")]
    [InlineData("1.005", "80")]
    [InlineData("0", "80")]
    [InlineData("-1", "80")]
    [InlineData("1.00", "0,100")]
    [InlineData("1.00", "100,100")]
    [InlineData("100", "")]
    [InlineData("100", "xyz")]
    [InlineData("100", "101")]
    [InlineData("1,00", "80")]
    public void RejectsInvalidBudgetSettings(string amount, string levels) =>
        Assert.Null(MonthlyBudget.Parse(Report(), Project, amount, levels));

    [Fact]
    public void AlertsPersistAcrossRestartResetMonthlyAndKeepForecastAndReachedSeparate()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var report = Report(Row(1, ios:true));
            var book = new BudgetBook(dir.FullName);
            var rule = MonthlyBudget.Parse(report, null, "10.00", "100, 80")!;
            Assert.Equal([80,100], rule.Thresholds);
            Assert.Throws<ArgumentException>(()=>book.Set("other", null, rule));
            Assert.True(book.Set("org", null, rule));
            Assert.True(book.Watches("team"));
            Assert.Empty(book.Evaluate(report with { AllProjects = false }));
            var first = book.Evaluate(report);
            Assert.Equal(2, first.Count);
            Assert.All(first, item => Assert.Equal("Budget forecast", item.Title));
            book = new(dir.FullName);
            Assert.Empty(book.Evaluate(report));
            var higher = Report(Row(1, ios:true), Row(2, ios:true));
            Assert.Equal("Budget threshold reached", Assert.Single(book.Evaluate(higher)).Title);
            Assert.Empty(book.Evaluate(higher));
            Assert.Empty(book.Evaluate(higher with { AccountId = "elsewhere" }));
            Assert.True(book.Set("org", Project, rule with { ProjectId = Project, Limit = 8 }));
            Assert.Equal(2, book.Evaluate(higher).Count);
            Assert.True(book.Set("org", Project, null));
            Assert.Null(book.Find("org", Project));
            var next = Month.AddMonths(1);
            var reset = Report(Row(1,ios:true,at:next)) with { AsOf = next.AddDays(10), Usage = [Rates(next)] };
            Assert.Equal(2, book.Evaluate(reset).Count);
            Assert.Empty(new BudgetBook(dir.FullName).Evaluate(reset));
            Assert.All(first, a => Assert.DoesNotContain("$", a.Description));
        }
        finally { dir.Delete(true); }
    }
}
