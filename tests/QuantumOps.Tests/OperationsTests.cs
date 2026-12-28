namespace QuantumOps.Tests;

public partial class OperationsTests
{
    [Fact]
    public void SummaryExcludesPausedServicesAndShowsRecovery()
    {
        var now = DateTimeOffset.UtcNow;
        var s = new MonitoredService("Sample", "https://example.test/", false,
            [new(now.AddMinutes(-1), "Timeout", null, 9, null), new(now, "HTTP 200", 200, 10, null)]);
        Assert.Equal("1 healthy · 0 slow · 0 down · 0 pending", Operations.Status([s, s with { Paused = true }]));
        Assert.Contains("Recovered", Assert.Single(Operations.Events(s)));
        Assert.Equal("No active services", Operations.Status([]));
    }
}
