using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

sealed class CaptureIngestion : HttpMessageHandler
{
    public const string Host = "s123456.test.betterstackdata.com";
    public const string Token = "fictional-source-only";
    public List<string> Bodies { get; } = [];
    public HttpStatusCode Response { get; set; } = HttpStatusCode.Accepted;
    public bool Offline { get; set; }
    public TaskCompletionSource? HoldRequest { get; init; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri($"https://{Host}/"), request.RequestUri);
        Assert.Equal("Bearer " + Token, request.Headers.Authorization?.ToString());
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.Equal("application/json", request.Content?.Headers.ContentType?.MediaType);
        Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
        if (HoldRequest != null)
        {
            HoldRequest.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }
        if (Offline) throw new HttpRequestException("private address");
        return new(Response);
    }
}

sealed class IngestionClock : TimeProvider
{
    public long Seconds;
    public override long TimestampFrequency => 1;
    public override long GetTimestamp() => Seconds;
}

public sealed class BetterStackTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    string Preference => Path.Combine(root.FullName, "diagnostic-sharing.json");
    public void Dispose() => root.Delete(true);
    BetterStack Create(CaptureIngestion capture) =>
        BetterStack.Create(root.FullName, CaptureIngestion.Host, CaptureIngestion.Token, capture)!;

    [Theory]
    [InlineData("http://s123456.test.betterstackdata.com")]
    [InlineData("s123456.test.betterstackdata.com.evil.test")]
    [InlineData("s123456.test.betterstackdata.com@evil.test")]
    [InlineData("s123456.test.betterstackdata.com/path")]
    [InlineData("localhost")]
    [InlineData(null)]
    public void DiagnosticSharingRejectsInvalidDestinations(string? host)
    {
        Assert.Null(BetterStack.Create(root.FullName, host, CaptureIngestion.Token));
        Assert.Null(BetterStack.Create(root.FullName, CaptureIngestion.Host, "invalid\ncredential"));
    }

    [Fact]
    public async Task DiagnosticSharingDefaultsOnButWaitsForVisibleNoticeEvenOnExit()
    {
        new DiagnosticLog(root.FullName).Record(DiagnosticCode.OfflineCatalog);
        var capture = new CaptureIngestion();
        var clock = new IngestionClock();
        using var sender = BetterStack.Create(root.FullName, CaptureIngestion.Host, CaptureIngestion.Token, capture, clock)!;
        Assert.True(sender.Enabled);
        Assert.True(sender.ShowNotice);
        var log = new DiagnosticLog(root.FullName, sharing: sender);
        log.Record(DiagnosticCode.Startup);
        clock.Seconds = 120;
        await sender.FlushAsync();
        sender.FlushOnExit();
        Assert.Empty(capture.Bodies);
        sender.NoticeShown();
        clock.Seconds += 29;
        sender.NoticeShown();
        sender.FlushOnExit();
        Assert.Empty(capture.Bodies);
        clock.Seconds++;
        Assert.True(await sender.FlushAsync());
        var body = Assert.Single(capture.Bodies);
        Assert.Contains("Startup", body);
        Assert.DoesNotContain("OfflineCatalog", body);
        Assert.Equal(2, log.Snapshot().Length);
    }

    [Fact]
    public async Task DiagnosticSharingNeverBackfillsOrForwardsArbitraryText()
    {
        var capture = new CaptureIngestion();
        using var sender = Create(capture);
        Assert.True(sender.SetEnabled(false));
        var log = new DiagnosticLog(root.FullName, sharing: sender);
        log.Record(DiagnosticCode.Startup);
        Assert.False(sender.Enabled);
        Assert.False(await sender.TestAsync());
        await sender.FlushAsync();
        Assert.Empty(capture.Bodies);
        Assert.True(sender.SetEnabled(true));
        sender.Enqueue(new(DateTimeOffset.UtcNow.AddDays(-1), "private", DiagnosticCode.OfflineCatalog));
        new Diagnostics(log).Connection(new HttpRequestException("secret URL and project name"));
        var trace = log.MsiPath("upgrade")!;
        File.WriteAllText(trace, "Error 2803: private path and secret");
        log.ReadInstallerResults();
        Assert.True(await sender.FlushAsync());
        var body = Assert.Single(capture.Bodies);
        Assert.DoesNotContain(CaptureIngestion.Token, body);
        Assert.DoesNotContain("private", body);
        Assert.DoesNotContain("secret", body);
        Assert.DoesNotContain("Startup", body);
        Assert.DoesNotContain("OfflineCatalog", body);
        using var doc = JsonDocument.Parse(body);
        Assert.Contains(doc.RootElement.EnumerateArray(), item => item.GetProperty("code").GetString() == "ConnectionFailed");
        foreach (var item in doc.RootElement.EnumerateArray())
            Assert.Equal(["area", "code", "dt", "level", "message", "platform", "version"],
                item.EnumerateObject().Select(p => p.Name).Order());
        Assert.DoesNotContain(CaptureIngestion.Token, File.ReadAllText(Preference));
        using var other = BetterStack.Create(root.FullName, "s999999.test.betterstackdata.com", CaptureIngestion.Token);
        Assert.False(other!.Enabled);
    }

    [Fact]
    public async Task DiagnosticDismissalAndOptOutSurviveRestartAndOptOutDiscardsQueuedEvents()
    {
        var capture = new CaptureIngestion();
        using (var original = Create(new())) original.DismissNotice();
        using var sender = Create(capture);
        Assert.True(sender.Enabled);
        Assert.False(sender.ShowNotice);
        var log = new DiagnosticLog(root.FullName, sharing: sender);
        log.Record(DiagnosticCode.Startup);
        log.Clear();
        await sender.FlushAsync();
        Assert.Empty(capture.Bodies);
        log.Record(DiagnosticCode.Crash);
        Assert.True(sender.SetEnabled(false));
        log.Record(DiagnosticCode.Shutdown);
        await sender.FlushAsync();
        Assert.Empty(capture.Bodies);
        Assert.True(File.Exists(Preference));
        using var again = Create(new());
        Assert.False(again.Enabled);
        Assert.False(again.ShowNotice);
        Assert.False(await again.TestAsync());
        using var rotated = BetterStack.Create(root.FullName, "s111111.test.betterstackdata.com", "fictional-rotated-token", new CaptureIngestion());
        Assert.False(rotated!.Enabled);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("")]
    public void DiagnosticSharingPreservesUnreadablePreferencesAndStaysOff(string content)
    {
        File.WriteAllText(Preference, content);
        using var sender = Create(new());
        Assert.False(sender.Enabled);
        Assert.False(sender.ShowNotice);
        Assert.Equal(content, File.ReadAllText(Preference));
    }

    [Fact]
    public void DiagnosticSharingRequiresWritableStorageForTheDefault()
    {
        Directory.CreateDirectory(Preference);
        using var sender = Create(new());
        Assert.False(sender.Enabled);
        Assert.False(sender.SetEnabled(true));
        Assert.False(sender.Enabled);
    }

    [Fact]
    public async Task DiagnosticOptOutCancelsAnInFlightUploadAndKeepsLocalLogging()
    {
        var capture = new CaptureIngestion { HoldRequest = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using (var original = Create(new())) original.DismissNotice();
        using var sender = Create(capture);
        var log = new DiagnosticLog(root.FullName, sharing: sender);
        log.Record(DiagnosticCode.Refresh);
        var request = sender.FlushAsync();
        await capture.HoldRequest.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.True(sender.SetEnabled(false));
        Assert.False(await request.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        log.Record(DiagnosticCode.ConnectionFailed);
        sender.FlushOnExit();
        Assert.Single(capture.Bodies);
        Assert.Equal(2, log.Snapshot().Length);
    }

    [Fact]
    public async Task DiagnosticBatchesAreBoundedAndFailuresNeverReplayOrBlockLogging()
    {
        var capture = new CaptureIngestion { Response = HttpStatusCode.Redirect };
        using var sender = Create(capture);
        Assert.True(sender.SetEnabled(true));
        var log = new DiagnosticLog(root.FullName, sharing: sender);
        for (int i = 0; i < 80; i++) log.Record(DiagnosticCode.Refresh);
        Assert.False(await sender.FlushAsync());
        using var doc = JsonDocument.Parse(Assert.Single(capture.Bodies));
        Assert.Equal(64, doc.RootElement.GetArrayLength());
        capture.Offline = true;
        log.Record(DiagnosticCode.Crash);
        Assert.False(await sender.FlushAsync());
        await sender.FlushAsync();
        Assert.Equal(2, capture.Bodies.Count);
        Assert.Equal(81, log.Snapshot().Length);
    }
}

public partial class WindowTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiagnosticSharingWaitsForVisibleWindowWithoutRequiringAClick(bool hidden)
    {
        var dir = Directory.CreateTempSubdirectory();
        var capture = new CaptureIngestion();
        var clock = new IngestionClock();
        using var sender = BetterStack.Create(dir.FullName, CaptureIngestion.Host, CaptureIngestion.Token, capture, clock)!;
        var log = new DiagnosticLog(dir.FullName, sharing: sender);
        log.Record(DiagnosticCode.Startup);
        LocalSettings(dir).Save(new(StartHidden: hidden, MinimizeToTaskbar: true));
        var w = new MainWindow(new FixtureClient(_ => new("expo", "mobile", [Item()])),
            store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")), log: log, trayHost: new FakeTray());
        try
        {
            if (hidden) w.PrepareLogin();
            w.Show();
            if (hidden)
            {
                Assert.Equal(WindowState.Minimized, w.WindowState);
                clock.Seconds = 120;
                await sender.FlushAsync();
                Assert.Empty(capture.Bodies);
                w.RestoreFromTray();
            }
            clock.Seconds += 31;
            await sender.FlushAsync();
            Assert.Contains("Startup", Assert.Single(capture.Bodies));
            Press(w, "Dismiss notice");
            Assert.True(sender.Enabled);
            Assert.False(sender.ShowNotice);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DiagnosticSharingNoticeAndSettingsControlTheSamePreference()
    {
        var dir = Directory.CreateTempSubdirectory();
        var capture = new CaptureIngestion();
        using var sender = BetterStack.Create(dir.FullName, CaptureIngestion.Host, CaptureIngestion.Token, capture)!;
        var w = new MainWindow(new FixtureClient(_ => new("expo", "mobile", [Item()])),
            store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            browser: _ => throw new IOException("private-browser-details"),
            log: new DiagnosticLog(dir.FullName, sharing: sender));
        try
        {
            w.Show();
            Assert.True(Has(w, "Diagnostic sharing is on by default"));
            Press(w, "Settings");
            var toggle = Find<CheckBox>(w).Single(c => Equals(c.Content, "Share diagnostics with BuildFinch"));
            var test = Assert.Single(Buttons(w, "Send test event"));
            Assert.True(toggle.IsChecked);
            Assert.True(test.IsEnabled);
            Press(w, "Turn off sharing");
            Assert.False(sender.Enabled);
            Assert.False(sender.ShowNotice);
            Assert.False(toggle.IsChecked);
            Assert.False(test.IsEnabled);
            Assert.Empty(capture.Bodies);
            toggle.IsChecked = true;
            Click(test);
            await Until(() => Has(w, "accepted the test event"));
            Assert.Contains("BuildFinch test event", Assert.Single(capture.Bodies));
            Press(w, "About");
            Press(w, "Source on GitHub");
            Assert.True(await sender.FlushAsync());
            using var events = JsonDocument.Parse(capture.Bodies.Last());
            Assert.Contains(events.RootElement.EnumerateArray(), e => e.GetProperty("code").GetString() == "AboutOpened"
                && e.GetProperty("level").GetString() == "info");
            Assert.Contains(events.RootElement.EnumerateArray(), e => e.GetProperty("code").GetString() == "BrowserFailed"
                && e.GetProperty("level").GetString() == "error");
            Assert.DoesNotContain("private-browser-details", capture.Bodies.Last());
            Assert.DoesNotContain("github.com", capture.Bodies.Last());
            Assert.DoesNotContain("SettingsOpened", capture.Bodies.Last());
            Press(w, "Settings");
            toggle.IsChecked = false;
            Assert.False(sender.Enabled);
            Assert.False(test.IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
