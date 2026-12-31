using DnsClient;

namespace BuildFinch.Tests;

public partial class OperationsTests
{
    [Fact]
    public async Task FailedWatchSaveRemainsVisibleAfterLaterSuccessInSameRun()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "domain-watches.json");
            bool blockFirstSave = true;
            var engine = new DomainHealth((_, _, _, _) => Task.FromResult(new DomainAnswer(DnsState.Missing)),
                (uri, _) =>
                {
                    // Block the first atomic move, then restore storage for the next watch.
                    if (uri.Host == "first.test" && blockFirstSave)
                    {
                        blockFirstSave = false;
                        File.Delete(path);
                        Directory.CreateDirectory(path);
                    }
                    else if (Directory.Exists(path)) Directory.Delete(path);
                    return Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "OK", 200, 5, null));
                });
            var watches = new DomainWatches(folder.FullName, engine, TestContext.Current.CancellationToken);
            Assert.True(watches.Put(new("second.test", "", 6, 7, false, false, false, [])));
            Assert.True(watches.Put(new("first.test", "", 6, 7, false, false, false, [])));
            var results = new List<bool>();
            watches.CheckCompleted += results.Add;
            await watches.Run();
            Assert.Empty(watches.Items[0].History);
            Assert.Single(watches.Items[1].History);
            Assert.Equal([false], results);
            Assert.Contains("Could not update", watches.Warning);
            Assert.True(watches.NextDelay(DateTimeOffset.UtcNow) > TimeSpan.FromMinutes(59));
            await watches.Run("first.test");
            Assert.Equal([false, true], results);
            Assert.Null(watches.Warning);
            var restored = new DomainWatches(folder.FullName, engine, TestContext.Current.CancellationToken);
            Assert.Equal(2, restored.Items.Length);
            Assert.All(restored.Items, w => Assert.Single(w.History));
        }
        finally { folder.Delete(true); }
    }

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
