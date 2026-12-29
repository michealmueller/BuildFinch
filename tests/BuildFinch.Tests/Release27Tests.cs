using System.Xml.Linq;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public class Release27Tests
{
    [Fact]
    public void LoginEntriesQuotePathsAndRequestLoginModeOnAllPlatforms()
    {
        Assert.Equal("\"C:\\Program Files\\BuildFinch.exe\" --login",
            LoginStartup.Entry(@"C:\Program Files\BuildFinch.exe", "windows"));
        var exe = "/Apps/A & B/BuildFinch";
        var mac = XDocument.Parse(LoginStartup.Entry(exe, "mac"));
        Assert.Equal([exe, "--login"], mac.Descendants("array").Single().Elements().Select(e => e.Value));
        Assert.Equal("RunAtLoad", mac.Descendants("key").Last().Value);
        Assert.Single(mac.Descendants("true"));
        var linux = LoginStartup.Entry("/Apps/100% $test/BuildFinch", "linux");
        Assert.Contains("Exec=\"/Apps/100%% \\\\$test/BuildFinch\" --login\n", linux);
        Assert.Contains("Type=Application", linux);
        Assert.Throws<InvalidOperationException>(() => LoginStartup.Entry("bad\ncommand", "linux"));
        Assert.Throws<InvalidOperationException>(() => LoginStartup.Entry("dotnet", "windows"));
        Assert.Throws<InvalidOperationException>(() => LoginStartup.Entry(new string('a', 260), "windows"));
    }

    [Fact]
    public void TrayUsesNewestAvailableFileForEachPlatform()
    {
        var latest = Item("good") with { CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-15) };
        var ios = Item("ios") with { Platform = "IOS", FileType = "ipa" };
        Build[] source = [Item("old"), latest, ios,
            Item("expired") with { CreatedAt = DateTimeOffset.UtcNow, ExpirationDate = DateTimeOffset.UtcNow.AddMinutes(-2) },
            Item("active") with { CreatedAt = DateTimeOffset.UtcNow, Status = "IN_PROGRESS" },
            Item("missing") with { CreatedAt = DateTimeOffset.UtcNow, FileType = null }];
        Assert.Equal(latest, MainWindow.LatestForTray(source, "Android"));
        Assert.Equal(ios, MainWindow.LatestForTray(source, "iOS"));
        Assert.Null(MainWindow.LatestForTray([latest], "iOS"));
    }

    [Theory]
    [InlineData(-1, "Expired", false)]
    [InlineData(0, "Expired", false)]
    [InlineData(15.5, "15m left", true)]
    [InlineData(90, "1h left", true)]
    [InlineData(2850, "47h left", true)]
    [InlineData(4500, "3d left", false)]
    public void AvailabilityUsesCurrentTimeEvenWhenExpoFlagIsOld(double minutes, string display, bool warning)
    {
        var build = Item() with { ExpirationDate = DateTimeOffset.UtcNow.AddMinutes(minutes) };
        Assert.Equal(display, build.Remaining);
        Assert.Equal(warning, build.ExpiringSoon);
        Assert.Equal(minutes > 0, build.Available);
        Assert.Equal(minutes > 0, build.Installable);
        Assert.Equal(minutes > 0, DashboardSnapshot.From([build]).Latest.Any());
        Assert.Null(Item().Remaining);
        Assert.False((build with { Expired = true }).Available);
    }

    [Fact]
    public void ExpirationRespectsRulesAndPersistsDeduplicationAfterReadClearAndRestart()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var b = Item() with { ExpirationDate = DateTimeOffset.UtcNow.AddHours(10) };
            var feed = new ActivityFeed(dir.FullName);
            var options = new AlertSettings();
            feed.Observe("project", [b], false, options);
            Assert.Empty(feed.Expiring([b], options with { Expiring = false }));
            Assert.Empty(feed.Expiring([b], options with { Muted = ["Production"] }));
            Assert.Empty(feed.Expiring([b], options with { Rules = [new(AlertRule.Finished, "Android", "Production")] }));
            var rule = options with { Rules = [new(AlertRule.Expiring, "Android", "Production")] };
            Assert.Equal(b.Id, Assert.Single(feed.Expiring([b, b], rule)).BuildId);
            var next = new ActivityFeed(dir.FullName);
            next.Observe("project", [b], false, options);
            Assert.Equal(1, next.Unread);
            Assert.Single(next.Items);
            Assert.Empty(next.Expiring([b], rule));
            next.MarkRead();
            var reopened = new ActivityFeed(dir.FullName);
            reopened.Observe("project", [b], false, options);
            Assert.Equal(0, reopened.Unread);
            Assert.Single(reopened.Items);
            reopened.Clear();
            var cleared = new ActivityFeed(dir.FullName);
            cleared.Observe("project", [b], false, options);
            Assert.Empty(cleared.Items);
            Assert.Empty(cleared.Expiring([b], rule));
            Assert.Single(cleared.Expiring([b with { ExpirationDate = b.ExpirationDate!.Value.AddHours(1) }], rule));
            cleared.Observe("different", [b], false, options);
            Assert.Empty(cleared.Items);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void HistoryRetainsLatestFiftyWithBuildIdsAndExcludesDownloadPaths()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var feed = new ActivityFeed(dir.FullName);
            feed.Observe("app", [], false, new());
            for (int i = 0; i < 53; i++)
                feed.Download(new("app", $"id-{i}", "Android", "1", "42", "apk", "private-path",
                    DateTimeOffset.Now, DownloadState.Completed, null, null), new());
            var file = Path.Combine(dir.FullName, "activity.json");
            Assert.DoesNotContain("private-path", File.ReadAllText(file));
            var restored = new ActivityFeed(dir.FullName);
            restored.Observe("app", [], false, new());
            Assert.Equal(50, restored.Unread);
            Assert.Equal(50, restored.Items.Count);
            Assert.Equal("id-52", restored.Items.First().BuildId);
            Assert.Equal("id-3", restored.Items.Last().BuildId);
            File.WriteAllText(file, "{");
            var corrupt = new ActivityFeed(dir.FullName);
            corrupt.Observe("app", [], false, new());
            Assert.Empty(corrupt.Items);
            Assert.NotNull(corrupt.Warning);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void OfflineCacheLimitsScopeSizeAndSensitiveFields()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new CatalogCache(dir.FullName);
            var builds = Enumerable.Range(0, 105).Select(i => Item(i.ToString()) with {
                GitCommitMessage = "private-commit", InitiatedBy = "private-actor",
                PageUrl = "https://storage.example/file?signature=private" });
            Assert.True(store.Save("p", "app", DateTimeOffset.Now, builds));
            Assert.Null(store.Read("other"));
            var cached = Assert.IsType<CachedCatalog>(store.Read("p"));
            Assert.Equal(100, cached.Builds.Length);
            Assert.All(cached.Builds, b => Assert.Null(b.PageUrl));
            var file = Path.Combine(dir.FullName, "catalog.json");
            Assert.DoesNotContain("private", File.ReadAllText(file));
            File.WriteAllText(file, "not json");
            Assert.Null(store.Read("p"));
            Assert.True(store.Clear());
            Assert.False(File.Exists(file));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SummaryRequiresExactValidatedLinkAndNormalizesCommitLines()
    {
        var b = Item() with { GitCommitMessage = "  Fix title\n\n on Android  " };
        var message = b.ShareSummary();
        Assert.Contains("Android 1.2.3 (42)", message);
        Assert.Contains("Production", message);
        Assert.Contains("Fix title on Android", message);
        Assert.EndsWith(b.PageUrl, message);
        Assert.Null((b with { PageUrl = b.PageUrl + "?secret=1" }).ShareSummary());
        Assert.Null((b with { PageUrl = null }).ShareSummary());
    }
}
