using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    static ComboBox AnalyticsFilter(Window w, string name) =>
        Find<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == name);

    static Build Recent(string id, int days = 0) => Item(id) with
    {
        CreatedAt = DateTimeOffset.Now.AddDays(-days).AddMinutes(-10),
        BuildDurationMs = 90000, QueueDurationMs = 2000
    };

    [AvaloniaFact]
    public async Task AnalyticsOpensAtStartupFromSavedPreference()
    {
        var dir = Directory.CreateTempSubdirectory();
        var history = Path.Combine(dir.FullName, "history.json");
        var w = Open(_ => new("expo", "mobile", [Recent("started")]), historyFile: history);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Settings");
            Find<ComboBox>(w).Single(c => c.Items.Contains("Dashboard")).SelectedItem = "Analytics";
            w.Quit();
            w = Open(_ => new("expo", "mobile", [Recent("restored")]), historyFile: history, navigateToBuilds: false);
            await Until(() => Has(w, "Build outcomes"));
            Assert.True(Has(w, "1 of 1 succeeded"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task AnalyticsExpandsFailuresAndShowsMissingTimings()
    {
        var rows = Enumerable.Range(0, 8).Select(i => Recent($"failed-{i}", i) with
            { Status = "ERRORED", FileType = null, ErrorCode = null }).ToArray();
        var w = Open(_ => new("expo", "mobile", rows));
        try
        {
            await Until(() => Has(w, "8 of 8 loaded"));
            Press(w, "Analytics");
            Assert.Equal(6, Buttons(w, "View failure").Count());
            Assert.True(Has(w, "Unspecified × 8"));
            Press(w, "Show more failures");
            Assert.Equal(8, Buttons(w, "View failure").Count());
            Assert.Empty(Buttons(w, "Show more failures"));
            AnalyticsFilter(w, "Chart metric").SelectedIndex = 2;
            Assert.True(Has(w, "No successful builds with timing data."));
        }
        finally { w.Quit(); }
    }

    [Fact]
    public async Task AnalyticsMapsOnlyErrorCodeAndTimingFields()
    {
        using var client = Direct(req =>
        {
            var query = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.Contains("buildDuration", query);
            Assert.Contains("buildQueueTime", query);
            Assert.Contains("errorCode", query);
            return Data(new { data = new { app = new { byId = new { id = TestProject.Id,
                ownerAccount = new { name = "team" }, slug = "mobile", builds = new[] { new {
                    id = BuildId, platform = "ANDROID", status = "ERRORED", createdAt = DateTimeOffset.Now,
                    error = new { errorCode = "BUILD_ERROR", message = "sensitive-log" },
                    metrics = new { buildDuration = 90000, buildQueueTime = 2000 }
                } }
            } } } });
        });
        var row = Assert.Single((await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id)).Builds);
        Assert.Equal("BUILD_ERROR", row.ErrorCode);
        Assert.Equal(90000, row.BuildDurationMs);
        Assert.Equal(2000, row.QueueDurationMs);
        Assert.DoesNotContain("sensitive-log", System.Text.Json.JsonSerializer.Serialize(row));
    }

    [AvaloniaFact]
    public async Task AnalyticsFiltersChartsAndOpensCorrectFailure()
    {
        var failed = Recent("failure", 2) with { Status = "ERRORED", FileType = null, ErrorCode = "GRADLE_ERROR" };
        var w = Open(_ => new("expo", "mobile", [Recent("success", 1),
            Recent("ios", 10) with { Platform = "IOS", BuildProfile = "preview" }, failed, Recent("previous", 40)]));
        try
        {
            await Until(() => Has(w, "4 of 4 loaded"));
            Press(w, "Analytics");
            Assert.True(Has(w, "2 of 3 succeeded"));
            Assert.True(Has(w, "33.3%"));
            Assert.True(Has(w, "1m 30s"));
            Assert.True(Has(w, "GRADLE_ERROR × 1"));
            Assert.True(Has(w, "Build outcomes"));
            AnalyticsFilter(w, "Chart metric").SelectedIndex = 1;
            Assert.True(Has(w, "Overall  33.3%"));
            AnalyticsFilter(w, "Chart metric").SelectedIndex = 2;
            Assert.True(Has(w, "Median build time"));
            AnalyticsFilter(w, "Analytics period").SelectedIndex = 0;
            Assert.True(Has(w, "1 of 2 succeeded"));
            Press(w, "View failure");
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == failed.Id);
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == "GRADLE_ERROR");
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == "2s");
            Press(w, "Close");
            AnalyticsFilter(w, "Analytics period").SelectedIndex = 2;
            Assert.True(Has(w, "3-day groups"));
            AnalyticsFilter(w, "Analytics platform").SelectedItem = "iOS";
            Assert.Empty(Buttons(w, "View failure"));
            Assert.True(Has(w, "1 of 1 succeeded"));
            AnalyticsFilter(w, "Analytics environment").SelectedItem = "Production";
            Assert.True(Has(w, "No builds match"));
            Press(w, "Builds");
            Assert.True(Has(w, "4 of 4 loaded"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AnalyticsFetchesEarlierPagesWithoutChangingBuildListOrSendingAlerts()
    {
        var fail = true;
        var calls = 0;
        var popups = new List<ActivityItem>();
        var w = Open(offset =>
        {
            if (offset != 20)
                return new("expo", "p", Enumerable.Range(0, 20).Select(i => Recent($"new-{i}", 2)).ToArray());
            calls++;
            if (fail) throw new HttpRequestException();
            return new("expo", "p", [Recent("extra", 10) with { Status = "ERRORED", FileType = null }]);
        }, popup: popups.Add);
        try
        {
            await Until(() => Has(w, "20 of 20 loaded"));
            Assert.Equal(0, calls);
            Press(w, "Analytics");
            await Until(() => Has(w, "Partial history"));
            Assert.True(Has(w, "20 of 20 succeeded"));
            fail = false;
            Press(w, "Load more history");
            await Until(() => Has(w, "20 of 21 succeeded"));
            Assert.Single(Buttons(w, "View failure"));
            Assert.Empty(popups);
            Press(w, "Builds");
            Assert.True(Has(w, "20 of 20 loaded"));
            Assert.Empty(Buttons(w, "View failure"));
            Assert.Equal(2, calls);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AnalyticsRefreshRetainsSnapshotOfflineAndRecovers()
    {
        bool fail = false;
        int count = 1;
        var w = Open(_ => fail ? throw new HttpRequestException() :
            new("expo", "test", Enumerable.Range(0, count).Select(i => Recent(i.ToString(), 1)).ToArray()));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Analytics");
            fail = true;
            await w.AutoRefresh();
            Assert.True(Has(w, "Offline · Saved results only"));
            Assert.True(Has(w, "1 of 1 succeeded"));
            Assert.False(Has(w, "Compared with prior"));
            fail = false;
            count++;
            Press(w, "Refresh");
            await Until(() => Has(w, "2 of 2 succeeded"));
            Assert.False(Has(w, "Offline"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AnalyticsResetsForNewProjectAndSupportsShortcut()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = ProjectWindow(dir, new Vault { Value = Secret });
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            w.KeyPress(Key.D6, mod, PhysicalKey.None, null);
            w.KeyRelease(Key.D6, mod, PhysicalKey.None, null);
            AnalyticsFilter(w, "Analytics platform").SelectedItem = "iOS";
            AnalyticsFilter(w, "Analytics period").SelectedIndex = 2;
            await PickProject(w, OtherProject);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app") && Has(w, "Latest available builds"));
            Press(w, "Analytics");
            Assert.Equal("All platforms", AnalyticsFilter(w, "Analytics platform").SelectedItem);
            Assert.Equal("Last 30 days", AnalyticsFilter(w, "Analytics period").SelectedItem);
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
