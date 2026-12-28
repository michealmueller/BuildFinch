namespace QuantumOps.Tests;

public class ReleaseTests
{
    static Build Sample(string id, string platform, int day, string version = "2") =>
        new(id, platform, "FINISHED", "production", version, "20",
            DateTimeOffset.UnixEpoch.AddDays(day), false, platform == "IOS" ? "ipa" : "aab", null);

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
        var group = ReleaseGroup.From([Sample("a", "ANDROID", 1)]).Single();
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
