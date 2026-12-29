namespace BuildFinch.Tests;

public class ReleaseTests
{
    [Fact]
    public async Task WatchingDoesNotSwitchProjectsOrEnableDownloads()
    {
        var other = Guid.NewGuid().ToString("D");
        using var api = new ExpoClient(new Handler(_ => new(System.Net.HttpStatusCode.OK)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { data = new { app = new { byId = new
                { id = other, slug = "other", ownerAccount = new { name = "team" }, builds = Array.Empty<object>() } } } })
        }), new Handler(_ => throw new Exception()));
        api.RetryWithSavedCredential("fixture-sample", TestProject.Id);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("other", (await api.WatchSnapshot(other, ct)).ProjectName);
        Assert.Equal(TestProject.Id, api.ActiveId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await api.List(ExpoClient.Key(other), 0, ct));
        var watch = new ProjectWatch(new(other, "other", "team"));
        var active = Sample("a", "IOS", 1) with { Status = "IN_PROGRESS" };
        Assert.Empty(watch.Accept(new("expo", "other", [active]), new()));
        var done = new Page("expo", "other", [active with { Status = "FINISHED" }]);
        Assert.Single(watch.Accept(done, new()));
        Assert.Empty(watch.Accept(done, new()));
        watch.Failed(true);
        Assert.Empty(watch.Feed.Items);
        Assert.Empty(watch.Recent);
    }

    [Fact]
    public void DiagnosticEvidenceAndRepeatCountsRespectTheSelectedProfile()
    {
        var failure = Sample("a", "ANDROID", 2) with { Status = "ERRORED", ErrorCode = "GRADLE_ERROR" };
        Assert.Equal("Android compilation", BuildDiagnosis.Explain(failure).Area);
        Assert.Equal("Android compilation", BuildDiagnosis.Explain(failure, [new("Java heap space", true)]).Area);
        Assert.Equal("Memory limit", BuildDiagnosis.Explain(failure with { ErrorCode = null }, [new("Java heap space", true)]).Area);
        Assert.Equal("Cause unconfirmed", BuildDiagnosis.Explain(failure with { ErrorCode = null }).Area);
        Assert.Equal(2, BuildDiagnosis.Occurrences(failure, [failure, failure with { Id = "b" },
            failure with { Id = "c", BuildProfile = "preview" }, failure with { Id = "d", Status = "FINISHED" }]));
    }

    [Fact]
    public async Task LogsAreScopedFilteredAndRedacted()
    {
        var calls = 0;
        using var client = new HttpClient(new Handler(r =>
        {
            Assert.Null(r.Headers.Authorization);
            calls++;
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(
                "{\"level\":50,\"phase\":\"RUN_GRADLEW\",\"msg\":\"Gradle stopped\"}\nBearer fake-value\nhttps://example.org/path\nDone") };
        }));
        var log = await ExpoClient.ReadLogs(client, ["http://expo.dev/x", "https://expo.dev.example.org/",
            "https://storage.googleapis.com/test"], TestContext.Current.CancellationToken);
        Assert.True(log.Partial);
        Assert.Equal(1, calls);
        Assert.Equal("Gradle stopped", Assert.Single(log.Find("gradle", true)).Text);
        Assert.Equal("Gradle stopped", Assert.Single(log.Find(null, true, "Gradle")).Text);
        Assert.Empty(log.Find(null, false, "Install"));
        Assert.Null(LogLine.Parse("""{"phase":"private-value","msg":"Done"}""").Phase);
        Assert.Empty(log.Find("fake-value", false));
        Assert.Empty(log.Find("example.org", false));
        Assert.Empty(log.Find("Done", true));
        var output = Path.GetTempFileName();
        try
        {
            await BuildLog.Export(output, log.Find(null, true));
            Assert.Equal(["Gradle stopped"], File.ReadAllLines(output));
        }
        finally { File.Delete(output); }
    }

    [Fact]
    public void OffPageCompletions()
    {
        var a = Sample("a", "ANDROID", 1);
        Assert.Equal([a], BuildAutomation.Completions([a], [Sample("b", "IOS", 2)], true, id => id == "a"));
    }

    static Build Sample(string id, string platform, int day, string version = "2") =>
        new(id, platform, "FINISHED", "production", version, "20",
            DateTimeOffset.UnixEpoch.AddDays(day), false, platform == "IOS" ? "ipa" : "aab", null);

    [Fact]
    public void AutomationRequiresOptInAndANewCompletion()
    {
        var build = Sample("a", "ANDROID", 2);
        var current = Sample("b", "ANDROID", 3);
        var rule = new BuildAutomation(true, "Android", Folder: Path.GetTempPath());
        Assert.False(new BuildAutomation().Accepts(build));
        Assert.True(rule.Accepts(build));
        Assert.False(rule.Accepts(build with { Platform = "IOS" }));
        Assert.False(rule.Accepts(build with { BuildProfile = "preview" }));
        Assert.False(rule.Accepts(build with { Expired = true }));
        Assert.False(rule.Accepts(build with { FileType = "exe" }));
        Assert.Empty(BuildAutomation.Completions([build], []));
        Assert.Equal([build], BuildAutomation.Completions([build], [], hadSnapshot: true));
        Assert.Empty(BuildAutomation.Completions([build], [current]));
        Assert.Equal([current], BuildAutomation.Completions([build, current, current], [build]));
        Assert.Equal([build], BuildAutomation.Completions([build], [build with { Status = "IN_PROGRESS" }]));
    }

    [Fact]
    public void RetentionIsBoundToAutomatedHistoryFolderProjectAndAge()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var rule = new BuildAutomation(Days: 7, Folder: folder);
        var now = DateTimeOffset.UtcNow;
        var record = new DownloadRecord("test", "id", "Android", "1", "2", "apk",
            Path.Combine(folder, "test.apk"), now.AddDays(-8), DownloadState.Completed,
            new(1, "checksum"), null, "production", Automatic: true);
        Assert.True(rule.Eligible(record, "test", now));
        Assert.False(rule.Eligible(record, "other", now));
        Assert.False(rule.Eligible(record with { Automatic = false }, "test", now));
        Assert.False(rule.Eligible(record with { Finished = now }, "test", now));
        Assert.False(rule.Eligible(record with { Destination = Path.Combine(folder, "another", "test.apk") }, "test", now));
        Assert.False((rule with { Days = 0 }).Eligible(record, "test", now));
        var alerts = new AlertSettings(Rules: [new(AlertRule.Automatic, "Android", "Production")]);
        var feed = new ActivityFeed();
        Assert.NotNull(feed.Download(record, alerts));
        Assert.Null(feed.Download(record with { Automatic = false }, alerts));
    }
    [Theory]
    [InlineData("Signing credentials verified with 0 errors")]
    [InlineData("No tests failed")]
    [InlineData("0 errors, 0 warnings")]
    [InlineData("10 tests passed, 0 failed")]
    public void SuccessSummariesDoNotOverrideTheFailure(string summary)
    {
        var line = LogLine.Parse(summary);
        Assert.False(line.Error);
        var failed = Sample("a", "ANDROID", 1) with { Status = "ERRORED" };
        Assert.Equal("Android compilation", BuildDiagnosis.Explain(failed, [line, LogLine.Parse("Gradle compile failed")]).Area);
        Assert.Equal("Cause unconfirmed", BuildDiagnosis.Explain(failed, [line]).Area);
        Assert.True(LogLine.Parse("10 errors").Error);
        Assert.True(LogLine.Parse("0 errors during setup, but Gradle failed").Error);
        Assert.True(LogLine.Parse("{\"level\":50,\"msg\":\"0 errors\"}").Error);
    }

    [Theory]
    [InlineData(19999, false)]
    [InlineData(20000, true)]
    [InlineData(21000, true)]
    public async Task LogWindowKeepsTheLastFailure(int count, bool partial)
    {
        var content = string.Concat(Enumerable.Repeat("step\n", count)) + "fatal: compilation failed";
        using var http = new HttpClient(new Handler(_ => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(content) }));
        var log = await ExpoClient.ReadLogs(http, ["https://expo.dev/test"], TestContext.Current.CancellationToken);
        Assert.Equal(partial, log.Partial);
        Assert.Equal(20000, log.Lines.Length);
        Assert.Equal("fatal: compilation failed", Assert.Single(log.Find(null, true)).Text);
    }

    [Fact]
    public void TimestampTiesIncludeOnlyUnseenCompletions()
    {
        var a = Sample("a", "ANDROID", 2);
        var b = Sample("b", "IOS", 2);
        var old = Sample("old", "IOS", 1);
        var feed = new ActivityFeed();
        feed.Observe("test", [a], false, new());
        Assert.Equal([b], BuildAutomation.Completions([old, a, b, b], [a], true, feed.WasRunning, feed.IsUnseen));
        feed.Observe("test", [b], false, new());
        Assert.Empty(BuildAutomation.Completions([a, b], [b], true, feed.WasRunning, feed.IsUnseen));
        Assert.Empty(feed.Observe("test", [a, b], false, new()));
    }

    [Fact]
    public void LongSessionRetainsPendingBuildsAndReleasesCompletedIds()
    {
        var feed = new ActivityFeed();
        var job = Sample("active", "ANDROID", 1) with { Status = "IN_PROGRESS" };
        feed.Observe("test", [job], false, new());
        for (var i = 2; i <= 5000; i++)
            feed.Observe("test", [Sample(i.ToString(), "ANDROID", i)], false, new());
        Assert.Equal(2, feed.TrackedCount);
        Assert.Equal(50, feed.Items.Count);
        Assert.True(feed.WasRunning(job.Id));
        var done = job with { Status = "FINISHED" };
        Assert.Single(feed.Observe("test", [done], false, new()));
        Assert.Empty(feed.Observe("test", [done], false, new()));
        Assert.Equal(1, feed.TrackedCount);
    }

    [Fact]
    public async Task WatchFollowsOffPageCompletionOnceWithoutChangingRecentRows()
    {
        var watch = new ProjectWatch(new("other", "app", "owner"));
        var job = Sample("active", "ANDROID", 1) with { Status = "IN_PROGRESS" };
        watch.Accept(new("expo", "app", [job]), new());
        var page = new Page("expo", "app", Enumerable.Range(2, 20).Select(i => Sample(i.ToString(), "IOS", i)).ToArray());
        var calls = 0;
        Task<Build?> Resolve(string project, string id, CancellationToken ct)
        {
            Assert.Equal("other", project);
            Assert.Equal(job.Id, id);
            calls++;
            return Task.FromResult<Build?>(job with { Status = "FINISHED" });
        }
        var ct = TestContext.Current.CancellationToken;
        var events = await watch.Reconcile(page, new(), Resolve, ct);
        Assert.Single(events, e => e.BuildId == job.Id && e.Title == "Build finished");
        Assert.Equal(page.Builds, watch.Recent);
        Assert.Empty(await watch.Reconcile(page, new(), Resolve, ct));
        Assert.Equal(1, calls);
    }
    [Fact]
    public async Task WatchKeepsThePageOnTransientLookupsAndPropagatesAccessDenial()
    {
        var watch = new ProjectWatch(new("other", "app", "team"));
        var pending = Enumerable.Range(1, 7).Select(i => Sample(i.ToString(), "ANDROID", i) with { Status = "IN_QUEUE" }).ToArray();
        watch.Accept(new("expo", "app", pending), new());
        var page = new Page("expo", "app", [Sample("fresh", "ANDROID", 10)]);
        var attempted = new HashSet<string>();
        Task<Build?> Missing(string project, string id, CancellationToken ct)
        {
            attempted.Add(id);
            throw new HttpRequestException();
        }
        var ct = TestContext.Current.CancellationToken;
        Assert.Single(await watch.Reconcile(page, new(), Missing, ct));
        Assert.Equal(4, attempted.Count);
        Assert.Equal("fresh", Assert.Single(watch.Recent).Id);
        Assert.Empty(await watch.Reconcile(page, new(), Missing, ct));
        Assert.Equal(7, attempted.Count);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            watch.Reconcile(page, new(), (_, _, _) => throw new UnauthorizedAccessException(), ct));
    }
}
