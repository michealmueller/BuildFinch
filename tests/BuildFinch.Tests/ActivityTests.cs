using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public class ActivityTests
{
    static readonly Build Running = Item() with { Status = "IN_PROGRESS", FileType = null };
    static readonly AlertSettings Default = new();

    [Fact]
    public void DashboardChoosesLatestAvailableFileOfEachKindAndEnvironment()
    {
        var old = Item("old");
        var newer = Item("newer") with { CreatedAt = old.CreatedAt.AddMinutes(2) };
        var latest = Item("latest") with { CreatedAt = old.CreatedAt.AddMinutes(3), Expired = true };
        var bundle = Item("bundle") with { FileType = "aab" };
        var preview = Item("preview") with { BuildProfile = "preview" };
        var ios = Item("ios") with { Platform = "IOS", FileType = "ipa" };
        var failed = Item("failed") with { Status = "ERRORED" };
        var data = DashboardSnapshot.From([old, bundle, newer, latest, preview, ios, failed, Running,
            Item("missing") with { FileType = null }, Item("aborted") with { Status = "CANCELED" }, old]);
        Assert.Equal(10, data.Total);
        Assert.Equal(7, data.Finished);
        Assert.Equal(1, data.Failed);
        Assert.Equal(failed, Assert.Single(data.Errors));
        Assert.Equal(Running, Assert.Single(data.Active));
        Assert.Equal([newer, bundle, preview, ios], data.Latest);
    }

    [Theory]
    [InlineData("NEW", "FINISHED", "Build finished")]
    [InlineData("IN_QUEUE", "ERRORED", "Build failed")]
    [InlineData("IN_PROGRESS", "FINISHED", "Build finished")]
    [InlineData("PENDING_CANCEL", "CANCELED", null)]
    [InlineData("IN_QUEUE", "IN_PROGRESS", null)]
    public void OnlyNotifiesOnceOnTerminalTransition(string from, string to, string? title)
    {
        var feed = new ActivityFeed();
        Assert.Empty(feed.Observe("a", [Running with { Status = from }], false, Default));
        var final = Running with { Status = to };
        var alerts = feed.Observe("a", [final, final], false, Default);
        if (title == null) Assert.Empty(alerts);
        else Assert.Equal(title, Assert.Single(alerts).Title);
        Assert.Empty(feed.Observe("a", [final], false, Default));
        Assert.Equal(alerts.Count, feed.Unread);
        feed.MarkRead();
        Assert.Equal(0, feed.Unread);
        Assert.Equal(alerts.Count, feed.Items.Count);
        feed.Clear();
        Assert.Empty(feed.Items);
        Assert.Empty(feed.Observe("a", [final], false, Default));
    }

    [Fact]
    public void InitialLoadOlderPagesAndProjectChangesDoNotTriggerNewBuildAlerts()
    {
        var feed = new ActivityFeed();
        var existing = Item() with { CreatedAt = DateTimeOffset.UnixEpoch.AddHours(1) };
        Assert.Empty(feed.Observe("project", [existing], false, Default));
        Assert.Empty(feed.Observe("project", [Item("older")], true, Default));
        Assert.Empty(feed.Observe("project", [Item("backfill")], false, Default));
        var fresh = Item("fresh") with { CreatedAt = existing.CreatedAt.AddSeconds(1) };
        Assert.Equal("New build available", Assert.Single(feed.Observe("project", [fresh], false, Default)).Title);
        Assert.Empty(feed.Observe("other", [Running], false, Default));
        Assert.Empty(feed.Items);
        Assert.Equal(0, feed.Unread);
    }

    [Fact]
    public void OffPagePollingRotatesEvenIfOlderBuildsStayUnavailable()
    {
        var feed = new ActivityFeed();
        feed.Observe("a", Enumerable.Range(0, 8).Select(i => Running with { Id = i.ToString() }), false, Default);
        var first = feed.PendingOutside(["0"]);
        var second = feed.PendingOutside(["0"]);
        Assert.Equal(4, first.Length);
        Assert.Equal(4, second.Length);
        Assert.DoesNotContain("0", first.Concat(second));
        Assert.Equal(7, first.Union(second).Count());
    }

    [Fact]
    public void MutingDoesNotCreateDelayedAlerts()
    {
        var feed = new ActivityFeed();
        feed.Observe("a", [], false, Default);
        var preview = Item("ios") with { BuildProfile = "preview", Platform = "IOS" };
        var muted = Default with { Muted = ["Production"] };
        var alert = Assert.Single(feed.Observe("a", [Running, preview], false, muted));
        Assert.Contains("Preview", alert.Description);
        Assert.Empty(feed.Observe("a", [Item(), preview], false, muted));
        Assert.Empty(feed.Observe("a", [Item(), preview], false, Default));
        Assert.Empty(feed.Observe("a", [Item("new")], false, Default with { NewBuilds = false }));
        Assert.Equal("New build", Assert.Single(feed.Observe("a", [Running with { Id = "active" }], false, Default)).Title);
        Assert.Empty(feed.Observe("a", [Item("active")], false, Default with { Finished = false }));
        Assert.Empty(feed.Observe("a", [Item("failure") with { Status = "ERRORED" }], false, Default with { Failed = false }));
    }

    [Fact]
    public void DownloadsRespectEnvironmentAndEventSettingsAndExcludePaths()
    {
        var feed = new ActivityFeed();
        var record = new DownloadRecord("project", "abc", "Android", "1.0", "77", "apk",
            "private-file-name", DateTimeOffset.UtcNow, DownloadState.Completed, null, null, "production-apk");
        Assert.Null(feed.Download(record, Default with { Downloads = false }));
        Assert.Null(feed.Download(record, Default with { Muted = ["Production"] }));
        Assert.Null(feed.Download(record with { State = DownloadState.Canceled }, Default));
        var alert = feed.Download(record, Default);
        Assert.Equal("Download complete", alert?.Title);
        Assert.DoesNotContain("private-file-name", alert!.Description);
        Assert.True(feed.Download(record with { State = DownloadState.Failed }, Default)?.Failure);
    }

    [Fact]
    public void RetainsFiftyMostRecentNotificationsAndCapsBadge()
    {
        var feed = new ActivityFeed();
        feed.Observe("a", [], false, Default);
        feed.Observe("a", Enumerable.Range(1, 60).Select(i => Item(i.ToString()) with { AppBuildVersion = i.ToString() }), false, Default);
        Assert.Equal(50, feed.Items.Count);
        Assert.Equal(50, feed.Unread);
        Assert.Contains("(60)", feed.Items.First().Description);
    }

    [Fact]
    public void PreferencesPersistAndInvalidSettingsFallBackToDefaults()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "preferences.json");
        try
        {
            var prefs = new AlertPreferences(path);
            Assert.Equal(300, prefs.Value.Seconds);
            prefs.Save(new(0, false, false, false, false, false, ["Preview"]));
            var saved = new AlertPreferences(path).Value;
            Assert.Equal(0, saved.Seconds);
            Assert.False(saved.Includes("Preview"));
            Assert.True(saved.Includes("Production"));
            Assert.False(saved.Desktop || saved.NewBuilds || saved.Failed || saved.Finished || saved.Downloads);
            Assert.Throws<ArgumentOutOfRangeException>(() => prefs.Save(new(1)));
            File.WriteAllText(path, "{");
            var reset = new AlertPreferences(path);
            Assert.NotNull(reset.Warning);
            Assert.Equal(300, reset.Value.Seconds);
        }
        finally { File.Delete(path); dir.Delete(); }
    }
}
