namespace BuildFinch.Tests;

public partial class OperationsTests
{
    [Fact]
    public void ReportsWeightSamplesAndEscapeNames()
    {
        var now = DateTimeOffset.UtcNow;
        long h = ServiceHour.Index(now);
        var s = new MonitoredService("=fake", "https://example.test/", false, [])
            { Hours = [new(h - 169, 1, 0, 0, 0), new(h - 100, 1, 0, 0, 0), new(h, 3, 3, 3, 120)] };
        var week = AvailabilityRow.Create([s], now, 7);
        Assert.Equal(75d, week[0].UptimePercent);
        Assert.Equal(40d, week[0].MeanMs);
        Assert.Null(week[1].MeanMs);
        Assert.Equal(100d, week[2].UptimePercent);
        var month = AvailabilityRow.Create([s], now, 30);
        Assert.Null(month[1].UptimePercent);
        Assert.Equal(60d, month[0].UptimePercent);
        var csv = AvailabilityRow.Csv(month, now, 30);
        Assert.Contains("'=fake", csv);
        Assert.DoesNotContain("example.test", csv);
        var pdf = AvailabilityRow.Pdf("Test", now, Enumerable.Repeat(("Name", "Result"), 64));
        Assert.True(pdf.AsSpan().StartsWith("%PDF"u8));
    }
}
