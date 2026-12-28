namespace QuantumOps.Tests;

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
    public void CliRequiresMatchingStaticProjectAndSafeArguments()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "app.json"),
                System.Text.Json.JsonSerializer.Serialize(new { expo = new { extra = new { eas = new { projectId = TestProject.Id } } } }));
            File.WriteAllText(Path.Combine(folder.FullName, "eas.json"), "{\"build\":{\"preview\":{},\"--local\":{}}}");
            Assert.Equal("preview", Assert.Single(EasTool.Profiles(folder.FullName, TestProject.Id)));
            Assert.Throws<InvalidDataException>(() => EasTool.Profiles(folder.FullName, "00000000-1111-2222-3333-444444444444"));
            var tool = new EasTool("node", "bin/run");
            var start = tool.Command(folder.FullName, "android", "preview");
            Assert.False(start.UseShellExecute);
            Assert.False(start.Environment.ContainsKey("EXPO_TOKEN"));
            Assert.Contains("--non-interactive", start.ArgumentList);
            Assert.Throws<ArgumentException>(() => tool.Command(folder.FullName, "android", "--local"));
            File.WriteAllText(Path.Combine(folder.FullName, "app.config.js"), "");
            Assert.Throws<InvalidDataException>(() => EasTool.Profiles(folder.FullName, TestProject.Id));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void DiagnosticEvidenceAndRepeatCountsRespectTheSelectedProfile()
    {
        var failure = Sample("a", "ANDROID", 2) with { Status = "ERRORED", ErrorCode = "GRADLE_ERROR" };
        Assert.Equal("Android compilation", BuildDiagnosis.Explain(failure).Area);
        Assert.Equal("Memory limit", BuildDiagnosis.Explain(failure, [new("Java heap space", true)]).Area);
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
                "{\"level\":50,\"msg\":\"Gradle stopped\"}\nBearer fake-value\nhttps://example.org/path\nDone") };
        }));
        var log = await ExpoClient.ReadLogs(client, ["http://expo.dev/x", "https://expo.dev.example.org/",
            "https://storage.googleapis.com/test"], TestContext.Current.CancellationToken);
        Assert.True(log.Partial);
        Assert.Equal(1, calls);
        Assert.Equal("Gradle stopped", Assert.Single(log.Find("gradle", true)).Text);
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
    public void ProgressUsesExpoTimingWithoutGuessingQueuePosition()
    {
        var build = Sample("a", "ANDROID", 1) with { Status = "IN_QUEUE", WaitSeconds = 125 };
        Assert.Equal("Queued", BuildProgress.Stage(build));
        Assert.Equal("Elapsed 25:00:00 · Est. wait 2m 5s", BuildProgress.Timing(build, build.CreatedAt.AddHours(25)));
        var active = build with { Status = "IN_PROGRESS", WorkerStarted = build.CreatedAt.AddMinutes(2) };
        Assert.Contains("Worker 00:01:00", BuildProgress.Timing(active, build.CreatedAt.AddMinutes(3)));
        Assert.DoesNotContain("wait", BuildProgress.Timing(build with { WaitSeconds = null }, build.CreatedAt));
    }

    [Fact]
    public void SinglePlatformReviewsAndOffPageCompletions()
    {
        var a = Sample("a", "ANDROID", 1);
        var group = new ReleaseGroup("2", "Production", a, null, "Android");
        Assert.Equal("Ready for review", group.State);
        var passed = ReleaseReview.For(group, null) with { Status = "Passed", Pinned = true, Tags = "beta", AndroidTags = "QA" };
        var reset = ReleaseReview.For(group with { Android = a with { Status = "ERRORED" } }, passed);
        Assert.Equal("Untested", reset.Status);
        Assert.True(reset.Pinned);
        Assert.Empty(ReleaseReview.For(group with { Android = a with { Id = "next" } }, passed).AndroidTags);
        Assert.Equal("beta", reset.Tags);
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

    [Fact]
    public void ReportUsesOnlyExplicitReleaseFields()
    {
        var group = ReleaseGroup.From([Sample("internal-id", "ANDROID", 1) with
        {
            GitCommitMessage = "internal commit", PageUrl = "https://example.org/internal"
        }]).Single();
        var review = ReleaseReview.For(group, null) with
        {
            Notes = "  Better search  ", PrivateNotes = "internal QA", Steps = [new("internal task", true)]
        };
        Assert.Equal("Better search", ReleaseReport.StoreText(group, review));
        var report = ReleaseReport.Summary(group, review, DateTimeOffset.UnixEpoch);
        Assert.DoesNotContain("internal", report);
        Assert.Contains("1/1", report);
        Assert.Contains("iOS · Missing", report);
    }

    [Fact]
    public void ReliabilityWindowsExcludeCanceledAndUnrelatedBuilds()
    {
        var sample = Enumerable.Range(1, 20).Select(i => Sample(i.ToString(), "ANDROID", i) with
        {
            BuildDurationMs = i > 10 ? 120000 : 60000, Status = i > 18 ? "ERRORED" : "FINISHED",
            ErrorCode = i > 18 ? "COMPILE" : null
        }).ToArray();
        var result = BuildReliability.For(sample.Last(), [.. sample, sample.Last(),
            Sample("later", "ANDROID", 21), Sample("other", "IOS", 20),
            Sample("ignored", "ANDROID", 20) with { Status = "CANCELED" },
            Sample("preview", "ANDROID", 20) with { BuildProfile = "preview" }]);
        Assert.Equal(80d, result.Recent.SuccessRate);
        Assert.Equal(100d, result.Earlier.SuccessRate);
        Assert.Equal("COMPILE × 2", Assert.Single(result.Repeated));
        Assert.Contains("+100%", result.Summary());
        Assert.Null(BuildReliability.For(sample.First(), []).Recent.SuccessRate);
    }

    [Fact]
    public void AReplacementBuildRequiresFreshTesting()
    {
        var group = ReleaseGroup.From([Sample("a", "ANDROID", 1), Sample("old", "IOS", 1)]).Single();
        var review = ReleaseReview.For(group, null) with
        {
            Status = "Passed", Notes = "Visible", PrivateNotes = "Local", Steps = [new("Launch", true)]
        };
        Assert.Same(review, ReleaseReview.For(group, review));
        var updated = ReleaseReview.For(group with { Ios = Sample("i", "IOS", 2) }, review);
        Assert.False(updated.Steps.Single().Done);
        Assert.Equal("Untested", updated.Status);
        Assert.Equal("Local", updated.PrivateNotes);
        Assert.Empty(ReleaseReview.For(group with { Version = "3" }, review).Notes);
    }

    [Fact]
    public void ReleaseUsesNewestAttemptAndKeepsEnvironmentsSeparate()
    {
        var android = Sample("a", "ANDROID", 2);
        var ios = Sample("i", "IOS", 3);
        var groups = ReleaseGroup.From([android, ios, ios with { Id = "x", BuildProfile = "preview" },
            Sample("prior", "ANDROID", 1, "1"), Sample("bad", "IOS", 4) with { Status = "ERRORED" }]);
        Assert.Equal(3, groups.Length);
        Assert.Equal("Blocked", groups[0].State);
        Assert.Equal("prior", groups[0].Previous(android, groups)?.Id);
        Assert.Equal("Incomplete", groups[1].State);
        Assert.Equal("Ready for review", ReleaseGroup.From([android, ios]).Single().State);
        Assert.Equal("Blocked", ReleaseGroup.From([android, ios with { Expired = true }]).Single().State);
        Assert.Equal("In progress", ReleaseGroup.From([ios with { Status = "IN_QUEUE" }]).Single().State);
    }
}
