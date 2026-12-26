using System.Net;
using System.Net.Http.Json;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public class AnalyticsTests
{
    static readonly DateTimeOffset Now = new(new DateTime(2026, 5, 12, 12, 0, 0, DateTimeKind.Local));
    static Build BuildAt(string id, int day, string status = "FINISHED") =>
        Item(id) with { CreatedAt = Now.AddDays(day), Status = status };

    [Fact]
    public void RatesExcludeUndecidedBuildsButVolumeIncludesAllStatuses()
    {
        var rows = new[] { "FINISHED", "FINISHED", "ERRORED", "CANCELED", "IN_PROGRESS", "IN_QUEUE", "UNKNOWN" }
            .Select((status, i) => BuildAt(i.ToString(), 0, status));
        var stats = BuildStatistics.From(rows);
        Assert.Equal(7, stats.Total);
        Assert.Equal(3, stats.Decided);
        Assert.Equal(1, stats.Canceled);
        Assert.Equal(2, stats.Running);
        Assert.Equal("66.7%", BuildStatistics.Rate(stats.SuccessRate));
        Assert.Equal("33.3%", BuildStatistics.Rate(stats.FailureRate));
        var pending = BuildStatistics.From([BuildAt("a", 0, "CANCELED")]);
        Assert.Null(pending.FailureRate);
        Assert.Null(pending.SuccessRate);
        Assert.Equal("—", BuildStatistics.Rate(null));
    }

    [Theory]
    [InlineData(7, 7)]
    [InlineData(30, 30)]
    [InlineData(90, 30)]
    public void WindowsUseLocalCalendarDatesAndIgnoreDuplicatesAndFutureRows(int days, int bins)
    {
        var now = BuildAt("today", 0);
        var midnight = new DateTimeOffset(Now.LocalDateTime.Date.AddDays(1 - days));
        var first = BuildAt("first", 0, "ERRORED") with { CreatedAt = midnight.ToUniversalTime() };
        var snapshot = AnalyticsSnapshot.Create([now, now, first, BuildAt("previous", -days),
            BuildAt("previousFirst", 1-2*days), BuildAt("tooOld", -2*days), BuildAt("future", 1)], Now, days);
        Assert.Equal(2, snapshot.Current.Total);
        Assert.Equal(50d, snapshot.Current.FailureRate);
        Assert.Equal(2, snapshot.Previous!.Total);
        Assert.Equal(0d, snapshot.Previous.FailureRate);
        Assert.Equal(bins, snapshot.Trend.Length);
        Assert.Equal(1, snapshot.Trend[0].Stats.Failed);
        Assert.Equal(1, snapshot.Trend.Last().Stats.Succeeded);
        Assert.Equal(days, snapshot.Trend.Sum(b => b.End.DayNumber - b.Start.DayNumber + 1));
        Assert.Equal(first, Assert.Single(snapshot.Failures));
        Assert.All(snapshot.Trend.Skip(1).SkipLast(1), b => Assert.Null(b.Stats.FailureRate));
    }

    [Fact]
    public void TimingsUseSuccessfulBuildsAndIndependentValidSamples()
    {
        var rows = Enumerable.Range(1, 10).Select(i => BuildAt($"b{i}", 0) with
        {
            BuildDurationMs = i * 1000, QueueDurationMs = i == 1 ? 0 : null,
            CompletedAt = Now.AddSeconds(12)
        }).Concat([
            BuildAt("bad", 0) with { BuildDurationMs = -10, QueueDurationMs = -1, CompletedAt = Now.AddSeconds(-2) },
            BuildAt("zero", 0) with { BuildDurationMs = 0, QueueDurationMs = 4000 },
            BuildAt("fail", 0, "ERRORED") with { BuildDurationMs = 50000, QueueDurationMs = 7000 },
            BuildAt("no-data", 0)]);
        var stats = BuildStatistics.From(rows);
        Assert.Equal(10, stats.Timed);
        Assert.Equal(5500d, stats.MedianMs);
        Assert.Equal(9000d, stats.P90Ms);
        Assert.Equal(2, stats.Queued);
        Assert.Equal(2000d, stats.MeanQueueMs);
        Assert.Equal(12000d, stats.MeanElapsedMs);
        Assert.Equal(10, stats.ElapsedSamples);
        var missing = BuildStatistics.From([BuildAt("x", 0)]);
        Assert.Null(missing.MedianMs);
        Assert.Null(missing.P90Ms);
        Assert.Null(missing.MeanQueueMs);
        Assert.Null(missing.MeanElapsedMs);
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(-1d, "—")]
    [InlineData(0d, "0s")]
    [InlineData(30d, "<1s")]
    [InlineData(91000d, "1m 31s")]
    [InlineData(3720000d, "1h 2m")]
    public void TimeLabelsAreReadable(double? value, string label) =>
        Assert.Equal(label, BuildStatistics.Duration(value));

    [Fact]
    public void FiltersIncludeBothPeriodsAndKeepProfilesAndPlatformsSeparate()
    {
        Build[] rows = [BuildAt("success", -1), BuildAt("ios", -1, "ERRORED") with { Platform = "IOS" },
            BuildAt("preview", -1) with { BuildProfile = "preview" }, BuildAt("old", -8),
            BuildAt("old-ios", -9) with { Platform = "IOS" }];
        var filtered = AnalyticsSnapshot.Create(rows, Now, 7, "Android", "Production");
        Assert.Equal(1, filtered.Current.Total);
        Assert.Equal(1, filtered.Previous!.Total);
        Assert.Equal("Android · production", Assert.Single(filtered.Profiles).Name);
        var partial = AnalyticsSnapshot.Create(rows, Now, 7, complete: false);
        Assert.Null(partial.Previous);
        Assert.Equal(3, partial.Profiles.Length);
        Assert.Equal("iOS · production", partial.Profiles.First().Name);
    }

    [Fact]
    public async Task HistoryReadsAreBoundedAndUseRawOffsetsWhenPagesOverlap()
    {
        var start = DateOnly.FromDateTime(Now.LocalDateTime).AddDays(-59);
        var offsets = new List<int>();
        using var client = Client(req =>
        {
            var offset = int.Parse(req.RequestUri!.Query.Split('&')[0].Split('=')[1]);
            offsets.Add(offset);
            var page = Enumerable.Range(offset, 20).Select(i => BuildAt(i.ToString(), -1)).ToArray();
            if (offset == 20) page[0] = BuildAt("existing", 0);
            if (offset == 120) page[19] = BuildAt("older", -60);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Page("expo", "project", page)) };
        });
        var history = new AnalyticsHistory([BuildAt("existing", 0)], 20, true);
        var partial = await history.Extend(client, "projects/test/builds", start, default);
        Assert.Equal(100, partial.Rows.Length);
        Assert.Equal([20, 40, 60, 80, 100], offsets);
        Assert.False(partial.Covers(start));
        var complete = await partial.Extend(client, "projects/test/builds", start, default);
        Assert.True(complete.Covers(start));
        Assert.Equal(120, offsets.Last());
        Assert.Equal(6, offsets.Count);
        Assert.Single(history.Rows);
    }

    [Fact]
    public async Task RepeatedPagesAndCancellationLeaveHistoryUnchanged()
    {
        var existing = BuildAt("same", 0);
        var history = new AnalyticsHistory([existing], 20, true);
        using var client = Client(_ => new(HttpStatusCode.OK)
            { Content = JsonContent.Create(new Page("expo", "project", [existing])) });
        var day = DateOnly.FromDateTime(Now.LocalDateTime).AddDays(-7);
        await Assert.ThrowsAsync<InvalidDataException>(() => history.Extend(client, "builds", day, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            history.Extend(client, "builds", day, new CancellationToken(true)));
        Assert.Single(history.Rows);
    }
}
