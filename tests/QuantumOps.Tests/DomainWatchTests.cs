using DnsClient;

namespace QuantumOps.Tests;

public partial class OperationsTests
{
    [Fact]
    public async Task DomainScheduleIsOptInRetainedAndRedacted()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            int calls = 0;
            string record = "v=spf1 -all";
            var engine = new DomainHealth((name, type, resolver, _) =>
            {
                calls++;
                Assert.Equal(Resolver.Device, resolver);
                return Task.FromResult(type == QueryType.TXT && name == "example.test"
                    ? new DomainAnswer(DnsState.Found, new DomainRecord(record, calls))
                    : new DomainAnswer(DnsState.Missing));
            }, (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 5, null)));
            var token = TestContext.Current.CancellationToken;
            var watches = new DomainWatches(folder.FullName, engine, token);
            var notices = new List<ActivityItem>();
            watches.Notify += notices.Add;
            await watches.Run();
            Assert.Equal(0, calls);
            Assert.Null(watches.NextDelay(DateTimeOffset.UtcNow));
            var old = new WatchSample(DateTimeOffset.UtcNow.AddDays(-2), [], null, null);
            Assert.True(watches.Put(new("example.test", "key", 6, 1, false, true, false, [old])));
            Assert.Empty(watches.Items[0].History);
            await watches.Run();
            int total = calls;
            Assert.Equal(TimeSpan.FromHours(1), watches.NextDelay(DateTimeOffset.UtcNow));
            await watches.Run();
            Assert.Equal(total, calls);
            await watches.Run("example.test");
            Assert.Empty(notices);
            record = "v=spf1 ~all";
            await watches.Run("example.test");
            Assert.Contains("TXT", Assert.Single(notices).Description);
            Assert.DoesNotContain("spf1", File.ReadAllText(Path.Combine(folder.FullName, "domain-watches.json")));
            var restored = new DomainWatches(folder.FullName, engine, token);
            Assert.Equal(3, Assert.Single(restored.Items).History.Length);
            Assert.True(restored.Clear());
            Assert.True(restored.Put(restored.Items[0] with { Paused = true }));
            Assert.Null(restored.NextDelay(DateTimeOffset.UtcNow));
            Assert.Empty(Assert.Single(restored.Items).History);
            Assert.True(restored.Remove("example.test"));
            Assert.Empty(restored.Items);
        }
        finally { folder.Delete(true); }
    }
}
