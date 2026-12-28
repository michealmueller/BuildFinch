namespace QuantumOps.Tests;

public partial class OperationsTests
{
    [Fact]
    public void RetentionKeepsOpenIncidentsAndDropsExpiredSamples()
    {
        var now = DateTimeOffset.UtcNow;
        var old = now.AddDays(-10);
        var service = new MonitoredService("Sample", "https://example.test/", false,
            [new(old, "HTTP 500", 500, 10, null), new(now, "HTTP 500", 500, 10, null)])
        {
            Incidents = [new(now, null, 1, "Down"), new(old, old, 1, "Down")],
            Hours = [new(ServiceHour.Index(old), 1, 0, 1, 10)]
        };
        var options = new MonitorOptions([service]) { RetentionDays = 7, MaintenanceLog = [new(old, "Mute")] };
        var trimmed = ServiceMonitor.Trim(options, now);
        Assert.Empty(trimmed.MaintenanceLog);
        Assert.Null(Assert.Single(trimmed.Services[0].Incidents).End);
        Assert.Empty(trimmed.Services[0].Hours);
        Assert.Equal(now, Assert.Single(trimmed.Services[0].History).At);
    }

    [Fact]
    public void SessionPreferenceCanBeReversedWithoutChangingTheProfile()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var root = folder.FullName;
            Assert.False(PrivateSession.Requested(root));
            Assert.True(PrivateSession.Set(root, true));
            Assert.True(PrivateSession.Requested(root));
            Assert.True(PrivateSession.Set(root, false));
            Assert.Empty(folder.GetFiles());
            var vault = new MemoryVault();
            vault.Save("sample");
            Assert.Equal("sample", vault.Read());
            vault.Forget();
            Assert.Null(vault.Read());
        }
        finally { folder.Delete(true); }
    }
}
