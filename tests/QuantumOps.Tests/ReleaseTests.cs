namespace QuantumOps.Tests;

public class ReleaseTests
{
    static Build Sample(string id, string platform, int day, string version = "2") =>
        new(id, platform, "FINISHED", "production", version, "20",
            DateTimeOffset.UnixEpoch.AddDays(day), false, platform == "IOS" ? "ipa" : "aab", null);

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
