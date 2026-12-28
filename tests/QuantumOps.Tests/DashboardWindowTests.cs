using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task FailedBuildShowsCodeSpecificAdviceAndRepeatCount()
    {
        var failed = Item() with { Status = "ERRORED", ErrorCode = "GRADLE_ERROR", FileType = null };
        var w = Open(_ => new("expo", "mobile", [failed, failed with { Id = "second" }]));
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Click(Buttons(w, "Details + QR").First());
            Assert.True(Has(w, "Same code on 2 failures"));
            Assert.True(Has(w, "first failed Gradle task"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task CommandCenterTracksBuildAcrossPagesAndStopsOnCompletion()
    {
        var active = Item("tracked") with { Status = "IN_QUEUE", WaitSeconds = 90 };
        Build[] rows = [active];
        var w = Open(_ => new("expo", "mobile", rows), favorite: _ => active, navigateToBuilds: false);
        try
        {
            await Until(() => Has(w, "Est. wait 1m 30s"));
            rows = [Item("new")];
            active = active with { Status = "IN_PROGRESS" };
            await w.AutoRefresh();
            Assert.True(Has(w, "Building"));
            active = active with { Status = "FINISHED" };
            await w.AutoRefresh();
            Assert.True(Has(w, "No builds running"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task FreshProfileOpensDashboardAndPollsEveryFiveMinutes()
    {
        var w = Open(_ => new("expo", "mobile", [Item()]), navigateToBuilds: false);
        try
        {
            await Until(() => Has(w, "Production   ·   APK"));
            Assert.True(Has(w, "Latest available builds"));
            Assert.True(w.RefreshTimer.IsEnabled);
            Assert.Equal(TimeSpan.FromMinutes(5), w.RefreshTimer.Interval);
            Click(Assert.Single(Buttons(w, "Settings")));
            Assert.Contains(Find<ComboBox>(w), c => Equals(c.SelectedItem, "Dashboard"));
            Click(Assert.Single(Buttons(w, "Notifications")));
            Assert.Equal("Every 5 minutes", Assert.Single(Find<ComboBox>(w)).SelectedItem);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopPopupIsNonActivatingAndClosesWithOwner()
    {
        var dir = Directory.CreateTempSubdirectory();
        var api = new FixtureClient(_ => new Page("expo", "mobile", []));
        var w = new MainWindow(api, store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "log.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "settings.json")));
        Window? preview = null;
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((sender, _) =>
        {
            if (sender != w && sender.Title == "QuantumOps") preview = sender;
        });
        try
        {
            w.Show();
            Press(w, "Open Expo");
            await Until(() => Has(w, "Latest available builds"));
            Click(Assert.Single(Buttons(w, "Notifications")));
            Click(Assert.Single(Buttons(w, "Test pop-up")));
            Assert.NotNull(preview);
            Assert.True(preview.IsVisible);
            Assert.False(preview.ShowActivated);
            Assert.False(preview.ShowInTaskbar);
            Assert.True(Has(preview, "Test notification"));
        }
        finally { w.Close(); File.Delete(Path.Combine(dir.FullName, "update-journal.json")); dir.Delete(); }
        Assert.False(preview.IsVisible);
    }

    [AvaloniaFact]
    public async Task DashboardShowsRealRowsDetailsAndDownloadActions()
    {
        var ready = Item();
        string? suggested = null;
        var w = Open(_ => new("expo", "mobile", [ready,
            Item("busy") with { Status = "IN_PROGRESS", FileType = null, AppBuildVersion = "43" },
            Item("bad") with { Status = "ERRORED", FileType = null, AppBuildVersion = "44" }]),
            o => { suggested = o.SuggestedFileName; return Task.FromResult<string?>(null); });
        try
        {
            await Until(() => Has(w, "3 of 3 loaded"));
            Click(Assert.Single(Buttons(w, "Dashboard")));
            Assert.True(Has(w, "Latest available builds"));
            Assert.True(Has(w, "Production   ·   APK"));
            Assert.True(Has(w, "(43)"));
            Assert.True(Has(w, "(44)"));
            Click(Assert.Single(Buttons(w, "Download")));
            Assert.Equal(ready.FileName, suggested);
            Click(Buttons(w, "Details + QR").First());
            Assert.True(Has(w, "Scan to open in Expo"));
            Click(Assert.Single(Buttons(w, "Close")));
            Click(Assert.Single(Buttons(w, "Builds")));
            Assert.True(Has(w, "3 of 3 loaded"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task NewAlertsAreBatchedReadAndClearedWithoutReplaying()
    {
        List<ActivityItem> popups = [];
        Build[] snapshot = [Item("one")];
        var w = Open(_ => new("expo", "mobile", snapshot), popup: popups.Add);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.Empty(popups);
            snapshot = [Item("two"), Item("three"), .. snapshot];
            await w.AutoRefresh();
            Assert.Equal("2 build updates", Assert.Single(popups).Title);
            Assert.True(BadgeCount(w, "Notifications") == 2);
            Click(Assert.Single(Buttons(w, "Notifications")));
            Assert.Equal(0, BadgeCount(w, "Notifications"));
            Assert.True(Has(w, "New build available"));
            Click(Assert.Single(Buttons(w, "Clear notifications")));
            await w.AutoRefresh();
            Assert.True(Has(w, "No notifications yet"));
            Assert.Single(popups);
            Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Show desktop pop-ups").IsChecked = false;
            snapshot = [Item("another"), .. snapshot];
            await w.AutoRefresh();
            Assert.True(Has(w, "New build available"));
            Assert.Single(popups);
            Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Production").IsChecked = false;
            Click(Assert.Single(Buttons(w, "Clear notifications")));
            snapshot = [Item("muted"), .. snapshot];
            await w.AutoRefresh();
            Assert.True(Has(w, "No notifications yet"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task TestPopupDoesNotPolluteActivityOrChangePreferences()
    {
        var previews = new List<ActivityItem>();
        var w = Open(_ => new("expo", "mobile", []), popup: previews.Add);
        try
        {
            await Until(() => Has(w, "0 of 0 loaded"));
            Click(Assert.Single(Buttons(w, "Notifications")));
            Click(Assert.Single(Buttons(w, "Test pop-up")));
            Assert.Equal("Test notification", Assert.Single(previews).Title);
            Assert.True(Has(w, "No notifications yet"));
            Assert.True(Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Show desktop pop-ups").IsChecked);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task TimerPollsCanBeDisabledAndStopsOnClose()
    {
        int requests = 0;
        var w = Open(_ => { requests++; return new("expo", "mobile", []); });
        try
        {
            await Until(() => Has(w, "0 of 0 loaded"));
            Assert.Equal(TimeSpan.FromMinutes(5), w.RefreshTimer.Interval);
            w.RefreshTimer.Interval = TimeSpan.FromMilliseconds(25);
            await Until(() => requests >= 2);
            Click(Assert.Single(Buttons(w, "Notifications")));
            var interval = Assert.Single(Find<ComboBox>(w));
            interval.SelectedIndex = 0;
            Assert.False(w.RefreshTimer.IsEnabled);
            int before = requests;
            await w.AutoRefresh();
            Assert.Equal(before, requests);
            Click(Assert.Single(Buttons(w, "Dashboard")));
            Assert.True(Has(w, "Auto off"));
            Click(Assert.Single(Buttons(w, "Refresh")));
            await Until(() => requests == before + 1);
            Click(Assert.Single(Buttons(w, "Notifications")));
            interval.SelectedIndex = 2;
            Assert.Equal(TimeSpan.FromMinutes(1), w.RefreshTimer.Interval);
            Assert.True(w.RefreshTimer.IsEnabled);
        }
        finally { w.Close(); }
        Assert.False(w.RefreshTimer.IsEnabled);
    }

    [AvaloniaFact]
    public async Task FailedRefreshRetainsAllPagesAndRecoversWithoutLosingFilters()
    {
        var offline = false;
        var w = Open(offset =>
        {
            if (offset == 20)
            {
                if (offline) throw new HttpRequestException();
                return new("expo", "mobile", [Item("last") with { Platform = "IOS", BuildProfile = "preview" }]);
            }
            return new("expo", "mobile", Enumerable.Range(0,20).Select(i => Item(i.ToString())).ToArray());
        });
        try
        {
            await Until(() => Has(w, "20 of 20 loaded"));
            Click(Assert.Single(Buttons(w, "Load older builds")));
            await Until(() => Has(w, "21 of 21 loaded"));
            Find<ComboBox>(w).Single(c => c.Items.Contains("iOS")).SelectedItem = "iOS";
            Assert.True(Has(w, "1 of 21 loaded"));
            offline = true;
            await w.AutoRefresh();
            Assert.True(Has(w, "Refresh failed"));
            Assert.True(Has(w, "1 of 21 loaded"));
            Click(Assert.Single(Buttons(w, "Dashboard")));
            Assert.True(Has(w, "last successful refresh"));
            offline = false;
            await w.AutoRefresh();
            Assert.False(Has(w, "Refresh failed"));
            Click(Assert.Single(Buttons(w, "Builds")));
            Assert.True(Has(w, "1 of 21 loaded"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task TracksRunningBuildThatLeavesTheNewestPage()
    {
        var active = Item() with { Status = "IN_PROGRESS", FileType = null };
        Build[] latest = [active];
        List<ActivityItem> alerts = [];
        var w = Open(_ => new("expo", "mobile", latest), saved: Item(), popup: alerts.Add);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            latest = [];
            await w.AutoRefresh();
            Assert.Equal("Build finished", Assert.Single(alerts).Title);
            await w.AutoRefresh();
            Assert.Single(alerts);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task DownloadCompletionAndFailureAppearInNotificationsAndDashboard()
    {
        var dir = Directory.CreateTempSubdirectory();
        var dest = Path.Combine(dir.FullName, "build.apk");
        var calls = 0;
        List<ActivityItem> alerts = [];
        var w = Open(_ => new("expo", "mobile", [Item()]), _ => Task.FromResult<string?>(dest),
            () => ++calls == 1 ? new(HttpStatusCode.Gone) : new(HttpStatusCode.OK)
            { Content = new ByteArrayContent([80,75,3,4]) }, popup: alerts.Add);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Download")));
            await Until(() => alerts.Count == 1);
            Click(Assert.Single(Buttons(w, "Download")));
            await Until(() => alerts.Count == 2);
            Click(Assert.Single(Buttons(w, "Notifications")));
            Assert.True(Has(w, "Download failed"));
            Assert.True(Has(w, "Download complete"));
            Click(Assert.Single(Buttons(w, "Dashboard")));
            Assert.True(Has(w, "Completed   ·"));
        }
        finally { w.Close(); File.Delete(dest); dir.Delete(); }
    }

    [AvaloniaFact]
    public async Task SlowFetchDoesNotOverlapAnotherPoll()
    {
        int started = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FixtureClient(load: async ct =>
        {
            started++;
            await release.Task.WaitAsync(ct);
            return new Page("expo", "mobile", [Item()]);
        });
        var dir = Directory.CreateTempSubdirectory();
        var w = new MainWindow(client, store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "log.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "settings.json")), popup: _ => { });
        try
        {
            w.Show();
            Press(w, "Open Expo");
            Click(Assert.Single(Buttons(w, "Builds")));
            await Until(() => started == 1);
            await w.AutoRefresh();
            Assert.Equal(1, started);
            release.SetResult();
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.Equal(1, started);
        }
        finally { w.Close(); File.Delete(Path.Combine(dir.FullName, "update-journal.json")); dir.Delete(); }
    }
}
