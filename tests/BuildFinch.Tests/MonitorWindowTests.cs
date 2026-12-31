namespace BuildFinch.Tests;

public class MonitorWindowTests
{
    [Fact]
    public void EarlierReadingPreservesLaterHourAndBoundsHistoryByNewestHour()
    {
        var start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        ServiceHour[] hours = [];
        void Add(int offset) => hours = ServiceHour.Add(hours, new(start.AddHours(offset), "OK", 200, 5, null));
        Add(0);
        Add(1);
        Add(0);
        Add(2);
        Assert.Equal([2, 1, 1], hours.Select(h => h.Count));
        Assert.Equal(20, hours.Sum(h => h.TotalMs));
        Add(720);
        Add(0);
        Assert.Equal([1L, 2L, 720L], hours.Select(h => h.Hour - ServiceHour.Index(start)));
    }

    [Fact]
    public void HourWindowsExcludeOlderSamplesAndPreserveGaps()
    {
        var now = DateTimeOffset.UtcNow;
        ServiceReading Reading(int age, int? status) => new(now.AddHours(-age), "sample", status, 15, null);
        var hours = ServiceHour.FromHistory([Reading(720, 200), Reading(719, 200), Reading(167, 500),
            Reading(24, 200), Reading(0, null), Reading(0, 204)]);
        Assert.Equal(4, hours.Length);
        var last = Assert.Single(ServiceHour.Period(hours, now, 24));
        Assert.Equal(2, last.Count);
        Assert.Equal(1, last.Success);
        Assert.Equal(1, last.Responses);
        Assert.Equal(15, last.TotalMs);
        Assert.Equal(3, ServiceHour.Period(hours, now, 168).Length);
        Assert.Equal(4, ServiceHour.Period(hours, now, 720).Length);
    }

    [Fact]
    public void MaintenanceSpansMidnightAndExcludesEnd()
    {
        var quiet = new MaintenanceWindow(new(22, 0), new(6, 0));
        Assert.True(quiet.Contains(new(22, 0)));
        Assert.True(quiet.Contains(new(0, 1)));
        Assert.False(quiet.Contains(new(6, 0)));
        Assert.False(quiet.Contains(new(12, 0)));
    }

    [Fact]
    public async Task CertificateThresholdAndMaintenanceSurviveRestartAndCleanup()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var now = DateTimeOffset.UtcNow;
            var monitor = new ServiceMonitor(folder.FullName, default, (_, _) =>
                Task.FromResult(new ServiceReading(now, "HTTP 200", 200, 42, now.AddDays(25))));
            var alerts = new List<ActivityItem>();
            monitor.Alert += alerts.Add;
            monitor.Configure(5, true);
            var local = TimeOnly.FromDateTime(DateTime.Now);
            monitor.Schedule(new(local.AddHours(-1), local.AddHours(1)));
            Assert.NotNull(monitor.Add("bad", "https://bad.test", new(CertificateDays: 10)));
            Assert.Null(monitor.Add("mail", "https://mail.test", new(CertificateDays: 30)));
            Assert.Empty(alerts);
            Assert.True(monitor.Muted);
            monitor.Schedule(null);
            await monitor.CheckAll();
            await monitor.CheckAll();
            Assert.Equal("Certificate expiring", Assert.Single(alerts).Title);
            var schedule = new MaintenanceWindow(new(21, 0), new(3, 0));
            monitor.Schedule(schedule);
            var restored = new ServiceMonitor(folder.FullName, default);
            var service = Assert.Single(restored.Options.Services);
            Assert.Equal(30, service.Rules.CertificateDays);
            Assert.Equal(3, service.Hours.Sum(h => h.Count));
            Assert.True(restored.ClearReadings());
            var cleared = new ServiceMonitor(folder.FullName, default);
            Assert.Empty(Assert.Single(cleared.Options.Services).Hours);
            Assert.Equal(schedule, cleared.Options.Maintenance);
        }
        finally { folder.Delete(true); }
    }
}
