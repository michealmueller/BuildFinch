using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("example.test", "https://example.test/")]
    [InlineData("https://example.test/health", "https://example.test/health")]
    [InlineData("http://example.test", null)]
    [InlineData("https://example.test:88", null)]
    [InlineData("example.test?key=private", null)]
    [InlineData("me:secret@example.test", null)]
    [InlineData("example.test#fragment", null)]
    [InlineData("file:///example", null)]
    [InlineData("not a hostname", null)]
    public void DiagnosticsOnlyAcceptsSingleHttpsSites(string text, string? expected) =>
        Assert.Equal(expected, NetworkProbe.Target(text)?.AbsoluteUri);

    [Fact]
    public void ConnectionReportDoesNotContainTargetOrProxyDetails()
    {
        var result = new NetworkResult(true, true, false, 100,
            new(DateTimeOffset.UtcNow, "HTTP 403", 403, 88, null));
        Assert.Contains("HTTP 403", result.Report);
        Assert.Contains("local DNS failure", result.Advice);
        Assert.DoesNotContain("://", result.Report);
        Assert.DoesNotContain("@", result.Report);
        Assert.DoesNotContain("private.test", (result with { Response = result.Response with
            { Status = null, Result = "https://private.test" } }).Report);
        Assert.Contains("proxy", (result with { Resolved = true, Response = result.Response with
            { Status = null, Result = "Timeout" } }).Advice);
    }

    [Fact]
    public async Task MonitorGroupsTransportWarningsAndKeepsHttpIncidentsDistinct()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var calls = new List<string>();
            var alerts = new List<ActivityItem>();
            bool outage = false;
            var session = new ServiceMonitor(dir.FullName, default, (target, _) =>
            {
                calls.Add(target.Host);
                int? status = !outage || target.Host == "healthy.test" ? 200 : target.Host == "api.test" ? 503 : null;
                return Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow,
                    status == null ? "DNS failure" : $"HTTP {status}", status, 12, null));
            });
            session.Configure(5, true);
            session.Alert += alerts.Add;
            foreach (var host in new[] { "one", "two", "api", "healthy" })
                Assert.Null(session.Add(host, $"https://{host}.test"));
            outage = true;
            session.SetMaintenance(true);
            await session.CheckAll();
            Assert.Empty(alerts);
            Assert.Equal(3, session.Options.Services.Count(s => s.State == "Down"));
            session.SetMaintenance(false);
            calls.Clear();
            await session.CheckFailed();
            Assert.Equal(3, calls.Count);
            Assert.DoesNotContain("healthy.test", calls);
            Assert.Equal(["Service down", "Possible connection problem"], alerts.Select(a => a.Title));
            await session.CheckAll();
            Assert.Equal(2, alerts.Count);
            Assert.True(session.ClearReadings());
            var saved = new ServiceMonitor(dir.FullName, default);
            Assert.Equal(4, saved.Options.Services.Length);
            Assert.All(saved.Options.Services, s => { Assert.Empty(s.History); Assert.Null(s.Outage); });
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task BulkRetryProtectsExistingFilesAndVerifiesRelocation()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var client = Client(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            string FileAt(string file) => Path.Combine(dir.FullName, file);
            DownloadRecord Failure(string id) => new("project", id, "ANDROID", "1", "2", "apk",
                FileAt("old.apk"), DateTimeOffset.UtcNow, DownloadState.Failed, null, null);
            var first = Failure("first");
            var conflict = Failure("conflict");
            var existing = FileAt(conflict.RetryBuild().FileName);
            File.WriteAllText(existing, "keep this");
            var other = Failure("other") with { Project = "other" };
            var canceled = Failure("canceled") with { State = DownloadState.Canceled };
            Assert.True(new LocalFile<DownloadLog>(dir.FullName, "downloads.json").Save(new(2, null,
                [first, first, conflict, other, canceled, Failure("canceled")])));
            var manager = new DownloadManager(client, FileAt("downloads.json"));
            Assert.Equal(2, manager.Failed("project").Length);
            Assert.Equal(1, manager.RetryFailed("project", dir.FullName, manager.History.ToArray(), null));
            await Until(() => manager.Jobs.Count == 0);
            var downloaded = manager.History.First();
            Assert.Equal(DownloadState.Completed, downloaded.State);
            Assert.Equal("keep this", File.ReadAllText(existing));
            Assert.Single(manager.Failed("project"));
            var moved = FileAt("moved.apk");
            File.Move(downloaded.Destination, moved);
            Assert.Contains("mismatch", await manager.Locate(downloaded, existing, default));
            Assert.Equal(downloaded, manager.History.First());
            Assert.Contains("SHA-256 matches", await manager.Locate(downloaded, moved, default));
            Assert.Equal(moved, new DownloadManager(client, FileAt("downloads.json")).History.First().Destination);
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task PrivateModeAndRetentionAreExplicitChoices()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            Press(w, "Settings");
            Press(w, "Privacy Center");
            var panel = Find<Expander>(w).Single(p => p.Header?.ToString() == "Session mode and service retention");
            panel.IsExpanded = true;
            var option = Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Use session-only mode after restart");
            Assert.False(option.IsChecked);
            option.IsChecked = true;
            Assert.True(PrivateSession.Requested(dir.FullName));
            Assert.False(PrivateSession.Enabled);
            option.IsChecked = false;
            Assert.False(PrivateSession.Requested(dir.FullName));
            var period = Find<ComboBox>(w).Single(c => c.SelectedItem?.ToString() == "Count limits");
            period.SelectedIndex = 2;
            Press(w, "Apply retention");
            Assert.Equal(0, new ServiceMonitor(dir.FullName, default).Options.RetentionDays);
            Press(w, "Confirm retention");
            await Until(() => Has(w, "Service retention updated"));
            Assert.Equal(7, new ServiceMonitor(dir.FullName, default).Options.RetentionDays);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task PrivacyCleanupRequiresConfirmationAndOnlyClearsSelectedRecords()
    {
        var dir = Directory.CreateTempSubdirectory();
        var project = dir.CreateSubdirectory(Path.Combine("projects", Guid.NewGuid().ToString("D")));
        var catalog = Path.Combine(project.FullName, "catalog.json");
        var activity = Path.Combine(dir.FullName, "activity.json");
        var unrelated = Path.Combine(dir.FullName, "sample.apk");
        foreach (var file in new[] { catalog, activity, unrelated }) File.WriteAllText(file, "{}");
        var w = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            Press(w, "Settings");
            Press(w, "Privacy Center");
            Press(w, "Clear offline catalogs");
            Press(w, "Cancel");
            Assert.True(File.Exists(catalog));
            Press(w, "Clear offline catalogs");
            Press(w, "Confirm cleanup");
            Assert.False(File.Exists(catalog));
            Assert.True(File.Exists(activity));
            Press(w, "Clear histories and cache");
            Press(w, "Confirm cleanup");
            await Until(() => Has(w, "Selected records cleared"));
            Assert.False(File.Exists(activity));
            Assert.True(File.Exists(unrelated));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task HomeHealthAndMonitorTrendFollowChecks()
    {
        var dir = Directory.CreateTempSubdirectory();
        var time = DateTimeOffset.UtcNow;
        var samples = Enumerable.Range(0, 16).Select(i => new ServiceReading(time.AddMinutes(i - 16),
            "HTTP 200", 200, 80 + 25 * (i * 7 % 13), null)).ToArray();
        var service = new MonitoredService("Checkout", "https://checkout.test/health", false, samples);
        new LocalFile<MonitorOptions>(dir.FullName, "service-monitor.json").Save(new([service], Alerts: true));
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(Theme: "Dark"));
        var code = 200;
        EnableHome(dir);
        var w = new MainWindow(Direct(), vault: new Vault { FailRead = true }, store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"), popup: _ => { },
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            serviceProbe: (_, _) => Task.FromResult(new ServiceReading(time, $"HTTP {code}", code, 430, null)));
        try
        {
            w.Width = 1320;
            w.Height = 1000;
            w.Show();
            Assert.True(Has(w, "1 healthy"));
            Press(w, "Open Service Monitor");
            Press(w, "Mute for 1 hour");
            await Until(() => Has(w, "Muted until"));
            code = 503;
            Press(w, "Check now");
            await Until(() => Has(w, "since first failure"));
            Assert.True(Has(w, "Last success"));
            Press(w, "History");
            Assert.True(Has(w, "HTTP response time"));
            CaptureGuide(w, "Monitor");
            Press(w, "Check failed services");
            Press(w, "Back to Home");
            Assert.True(Has(w, "1 down"));
            Assert.Single(Buttons(w, "Open Expo"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DownloadsEmptyStateAndBatchAction()
    {
        var dir = Directory.CreateTempSubdirectory();
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(Theme: "Dark"));
        var w = Launch(new Vault { Value = Secret }, dir);
        try
        {
            await Until(() => Has(w, "Production   ·   APK"));
            CaptureGuide(w, "Dashboard");
            Press(w, "Downloads");
            Assert.False(Buttons(w, "Retry failed").Single().IsEnabled);
            CaptureGuide(w, "Downloads");
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    static void CaptureGuide(Window window, string page)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("BUILDFINCH_PREVIEW") is { } target)
            frame.Save(Path.Combine(target, page + ".png"));
    }

    [AvaloniaFact]
    public async Task DiagnosticsAndPrivacyOpenWithoutExpo()
    {
        var dir = Directory.CreateTempSubdirectory();
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(Theme: "Dark"));
        var w = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            w.Width = 1280;
            w.Height = 840;
            await Until(() => Buttons(w, "Open Network Diagnostics").Length == 1);
            CaptureGuide(w, "Home");
            Press(w, "Open Network Diagnostics");
            CaptureGuide(w, "Network");
            Assert.False(Buttons(w, "Copy report").Single().IsEnabled);
            Find<TextBox>(w).Single().Text = "https://example.test?secret";
            await Until(() => Has(w, "Run checks to test"));
            Press(w, "Run checks");
            Assert.True(Has(w, "without credentials"));
            Press(w, "Settings");
            Press(w, "Privacy Center");
            CaptureGuide(w, "Privacy");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            Press(w, "Clear histories and cache");
            CaptureGuide(w, "Small");
            var button = Buttons(w, "Confirm cleanup").Single();
            Assert.True(button.IsEffectivelyVisible);
            var bottom = button.TranslatePoint(new Avalonia.Point(0, button.Bounds.Height), w);
            Assert.True(bottom?.Y <= w.Bounds.Height);
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
