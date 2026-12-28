namespace QuantumOps.Tests;

public partial class OperationsTests
{
    [Fact]
    public async Task OutagesSurviveRestartsAndRetainNotesThroughRecovery()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var now = DateTimeOffset.UtcNow;
            int call = 0;
            Task<ServiceReading> Probe(Uri _, CancellationToken token)
            {
                var at = now.AddMinutes(call++);
                return Task.FromResult(new ServiceReading(at, "HTTP", call < 3 ? 500 : 200, 40, null));
            }
            var monitor = new ServiceMonitor(folder.FullName, default, Probe);
            monitor.SetMaintenance(true);
            Assert.Null(monitor.Add("Sample", "https://example.test/"));
            Assert.Null(Incident.Mttr(monitor.Options.Services[0].Incidents));
            Assert.True(monitor.UpdateNote("https://example.test/", now, "Follow up"));
            await monitor.CheckAll();
            monitor = new(folder.FullName, default, Probe);
            await monitor.CheckAll();
            var items = Assert.Single(monitor.Options.Services).Incidents;
            var incident = Assert.Single(items);
            Assert.Equal(2, incident.Failures);
            Assert.Equal("Follow up", incident.Note);
            Assert.True(incident.Maintenance);
            Assert.Equal(2d, Incident.Mttr(items));
            Assert.Single(monitor.Options.MaintenanceLog);
            Assert.True(monitor.ClearReadings());
            Assert.Empty(monitor.Options.Services[0].Incidents);
            Assert.Empty(monitor.Options.MaintenanceLog);
        }
        finally { folder.Delete(true); }
    }
}
