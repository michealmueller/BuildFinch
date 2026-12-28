using System.Security.Cryptography;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using SkiaSharp;
using Avalonia.Headless.XUnit;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    static bool Verified(Window w) => Find<TextBlock>(w).Single(t => t.Text == "Verified download").IsEffectivelyVisible;

    [AvaloniaFact]
    public async Task StoreInstallUsesOnlyStoreUpdates()
    {
        using var f = new UpdateFixture();
        var original = AppPreferences.StoreBuild;
        AppContext.SetSwitch("QuantumOps.Store", true);
        MainWindow? w = null;
        try
        {
            w = OpenUpdates(f);
            await Until(() => Has(w, "Microsoft Store manages this installation"));
            Assert.Empty(Buttons(w, "Check for updates"));
            Assert.Empty(Buttons(w, "Update & Restart"));
            Assert.Empty(Buttons(w, $"Roll back to {UpdateClient.PreviousRelease}"));
            Press(w, "Settings");
            await Until(() => Has(w, "Software updates   Microsoft Store"));
            Assert.False(Has(w, "Recovery target"));
            Assert.Equal(0, f.Checks);
            Assert.Equal(0, f.Downloads);
        }
        finally
        {
            AppContext.SetSwitch("QuantumOps.Store", original);
            w?.Quit();
        }
    }

    [AvaloniaTheory]
    [InlineData("Light", 1040)]
    [InlineData("Dark", 1280)]
    public async Task AutomaticUpdateSignatureRendersAndRevealsNotesAndSettings(string theme, int width)
    {
        using var f = new UpdateFixture();
        new AppPreferences(Path.Combine(f.Dir.FullName, "settings.json")).Save(new(Theme: theme));
        var w = OpenUpdates(f);
        try
        {
            w.Width = width;
            await Until(() => Verified(w));
            using var frame = w.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var stream = new MemoryStream();
            frame.Save(stream);
            using var bitmap = SKBitmap.Decode(stream.ToArray());
            var banner = Find<Image>(w).Single(i => AutomationProperties.GetName(i) == "QuantumOps software updates");
            Assert.InRange(banner.Bounds.Width / banner.Bounds.Height, 4.9, 5.1);
            var origin = banner.TranslatePoint(default, w)!.Value;
            SKColor Pixel(double x, double y) => bitmap.GetPixel(
                (int)((origin.X + x * banner.Bounds.Width) * w.RenderScaling),
                (int)((origin.Y + y * banner.Bounds.Height) * w.RenderScaling));
            Assert.Equal(new SKColor(5, 12, 13), Pixel(.02, .5));
            Assert.Equal(new SKColor(100, 225, 207), Pixel(.06, .5));
            Assert.True(Has(w, "GitHub Releases"));
            Assert.True(Assert.Single(Buttons(w, "Update & Restart")).IsEffectivelyVisible);
            var remind = Assert.Single(Buttons(w, "Remind me tomorrow"));
            var install = Assert.Single(Buttons(w, "Update & Restart"));
            Assert.True(remind.Bounds.Right <= install.Bounds.Left);
            Assert.Equal(remind.Bounds.Center.Y, install.Bounds.Center.Y, 1);
            var notes = Find<Expander>(w).Single(e => e.Header?.ToString() == $"What's new in {f.Version}");
            var options = Find<Expander>(w).Single(e => e.Header?.ToString() == "Update settings");
            Assert.False(notes.IsExpanded);
            Assert.False(options.IsExpanded);
            notes.IsExpanded = true;
            options.IsExpanded = true;
            await Until(() => Find<TextBlock>(w).Any(t => t.Text == f.Notes && t.IsEffectivelyVisible));
            Assert.True(Assert.Single(Buttons(w, "Save & check")).IsEffectivelyVisible);
            Find<TextBox>(w).Single(t => t.Watermark == "HTTPS address or shared folder").Text = "new source";
            await Until(() => !Verified(w));
            Assert.False(Assert.Single(Buttons(w, "Update & Restart")).IsVisible);
            Assert.False(notes.IsVisible);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateSignatureSupportsSkippingWithoutNotesAndManualRetry()
    {
        using var f = new UpdateFixture { Notes = "" };
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Verified(w));
            var options = Find<Expander>(w).Single(e => e.Header?.ToString() == $"Version {f.Version} options");
            Assert.True(options.IsVisible);
            options.IsExpanded = true;
            await Until(() => Assert.Single(Buttons(w, "Skip version")).IsEffectivelyVisible);
            Press(w, "Skip version");
            await Until(() => Has(w, $"Skipping {f.Version}"));
            Assert.False(options.IsVisible);
            Assert.False(Verified(w));
            Press(w, "Check for updates");
            await Until(() => Verified(w));
            Assert.Equal(1, f.Downloads);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateSignatureNeverMarksCorruptPayloadVerified()
    {
        using var f = new UpdateFixture
        {
            Payload = () => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 0]) }
        };
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, "Update blocked"));
            Assert.False(Verified(w));
            Assert.False(Assert.Single(Buttons(w, "Update & Restart")).IsVisible);
            Assert.False(Find<ProgressBar>(w).Single(p => AutomationProperties.GetName(p) == "Update progress").IsVisible);
            f.Payload = null;
            Press(w, "Download update");
            await Until(() => Verified(w));
            Assert.Equal(2, f.Downloads);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateSignatureShowsSuccessfulRestartOnlyOnce()
    {
        using var f = new UpdateFixture { Version = AppPreferences.Version };
        var history = new LocalFile<UpdateHistory>(f.Dir.FullName, "update-history.json");
        Assert.True(history.Save(new(Pending: AppPreferences.Version)));
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, "Up to date"));
            Assert.True(Has(w, "installed successfully"));
            Assert.False(Verified(w));
            Assert.False(Assert.Single(Buttons(w, "Open GitHub release")).IsVisible);
            Press(w, "Check for updates");
            await Until(() => f.Checks == 2);
            w.Quit();
            w = OpenUpdates(f);
            await Until(() => Has(w, "Up to date"));
            Assert.False(Has(w, "installed successfully"));
        }
        finally { w.Quit(); }
    }

    sealed class WaitingUpdateStream() : MemoryStream([1, 2, 3, 4])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Position != 0) await Task.Delay(Timeout.Infinite, ct);
            return await base.ReadAsync(buffer[..2], ct);
        }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateProgressCanBeCanceledAndRetriedWithoutRestart()
    {
        using var f = new UpdateFixture
        {
            Payload = () => new(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new WaitingUpdateStream()) }
        };
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, "50% of"));
            var bar = Find<ProgressBar>(w).Single(p => AutomationProperties.GetName(p) == "Update progress");
            Assert.True(bar.IsEffectivelyVisible);
            Assert.False(bar.IsIndeterminate);
            Assert.Equal(50, bar.Value);
            Assert.False(Verified(w));
            Assert.False(Assert.Single(Buttons(w, "Update & Restart")).IsVisible);
            Press(w, "Cancel download");
            await Until(() => Has(w, "Download canceled"));
            Assert.False(bar.IsVisible);
            f.Payload = null;
            Press(w, "Download update");
            await Until(() => Has(w, $"QuantumOps {f.Version} is ready"));
            Assert.Equal(2, f.Downloads);
            w.Quit();
            w = OpenUpdates(f);
            await Until(() => Has(w, $"QuantumOps {f.Version} is ready"));
            Assert.Equal(2, f.Downloads);
        }
        finally { w.Quit(); }
    }

    static Task<PublisherStatus> UnsignedFixture(UpdateAsset asset, string path, CancellationToken ct) =>
        Task.FromResult(asset.Platform == "linux-x64" ? PublisherStatus.NotApplicable : PublisherStatus.Unsigned);

    static MainWindow OpenUpdates(UpdateFixture f, UpdateInstaller? installer = null, Action<ActivityItem>? popup = null)
    {
        var folder = f.Dir.FullName;
        var w = new MainWindow(new FixtureClient(_ => new("test", "mobile", [Item()])),
            historyFile: Path.Combine(folder, "downloads.json"), store: new Favorites(folder),
            settings: new AlertPreferences(Path.Combine(folder, "notifications.json")),
            popup: popup ?? (_ => { }), updateClient: f.Client(),
            installer: installer ?? new UpdateInstaller(_ => throw new Exception("Unexpected install"), inspect: UnsignedFixture));
        w.Show();
        Press(w, "Updates");
        return w;
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateEnablingDownloadsFetchesAvailablePackageOnceWithoutInstalling()
    {
        using var f = new UpdateFixture();
        var settings = new AppPreferences(Path.Combine(f.Dir.FullName, "settings.json"));
        settings.Save(new(DownloadUpdates: false));
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, $"{f.Version} is available"));
            Press(w, "About");
            Assert.True(Has(w, "3.9.4  ·  Multi-project dashboard"));
            Assert.True(Has(w, "3.9.3  ·  Build controls"));
            Assert.True(Has(w, "3.9.2  ·  Failure diagnostics"));
            Assert.True(Has(w, "3.9.1  ·  Build logs"));
            Assert.True(Has(w, "3.9.0  ·  Build Command Center"));
            Assert.True(Has(w, "3.8.5  ·  Release Center refinements"));
            Assert.True(Has(w, "3.8.4  ·  Build automation"));
            Assert.True(Has(w, "3.8.3  ·  Release assistant"));
            Assert.True(Has(w, "3.8.2  ·  Build intelligence"));
            Assert.True(Has(w, "3.8.1  ·  Release checklists"));
            Assert.True(Has(w, "3.8.0  ·  Release Center"));
            Assert.True(Has(w, "3.7.4  ·  Session privacy and retention"));
            Assert.True(Has(w, "3.7.3  ·  Availability and printable reports"));
            Assert.True(Has(w, "3.7.2  ·  Incident history"));
            Assert.True(Has(w, "3.7.1  ·  Scheduled domain monitoring"));
            Assert.True(Has(w, "3.7.0  ·  Operations dashboard"));
            Assert.True(Has(w, "3.6.12  ·  Domain Health advanced checks"));
            Assert.True(Has(w, "3.6.11  ·  Service Monitor history and alerts"));
            Assert.True(Has(w, "3.6.10  ·  Domain Health dashboard"));
            Assert.True(Has(w, "3.6.9  ·  Email diagnostics"));
            Assert.True(Has(w, "3.6.8  ·  Domain Health and connectivity"));
            Assert.True(Has(w, "3.6.7  ·  Everyday improvements"));
            Assert.True(Has(w, "3.6.6  ·  Home improvements"));
            Assert.True(Has(w, "3.6.5  ·  Midnight Mint"));
            Assert.True(Has(w, "3.6.4  ·  Service Monitor"));
            Assert.True(Has(w, "3.6.3  ·  Test maintenance"));
            Assert.True(Has(w, "3.6.2  ·  Service Monitor"));
            Assert.True(Has(w, "3.6.1  ·  System navigation"));
            Assert.True(Has(w, "3.6.0  ·  Toolbox"));
            Assert.True(Has(w, "3.5.4  ·  Release verification"));
            Assert.True(Has(w, "3.5.3  ·  Microsoft Store packaging"));
            Assert.True(Has(w, "3.5.2  ·  Automated release signing"));
            Assert.True(Has(w, "3.4.1  ·  Automatic downloads"));
            Press(w, "Updates");
            Assert.Equal(0, f.Downloads);
            Find<Expander>(w).Single(e => e.Header?.ToString() == "Update settings").IsExpanded = true;
            var automatic = Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Auto-download updates");
            automatic.IsChecked = true;
            await Until(() => Verified(w));
            Assert.True(Assert.Single(Buttons(w, "Update & Restart")).IsEnabled);
            automatic.IsChecked = false;
            automatic.IsChecked = true;
            Assert.Equal(1, f.Checks);
            Assert.Equal(1, f.Downloads);
            Assert.True(Verified(w));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateEnablingDownloadsRespectsDeferredVersion()
    {
        using var f = new UpdateFixture();
        new AppPreferences(Path.Combine(f.Dir.FullName, "settings.json")).Save(new(DownloadUpdates: false));
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, $"{f.Version} is available"));
            Press(w, "Remind me tomorrow");
            Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Auto-download updates").IsChecked = true;
            Assert.True(Has(w, "Reminder set"));
            Assert.Equal(0, f.Downloads);
            Press(w, "Check for updates");
            await Until(() => Verified(w));
            Assert.Equal(1, f.Downloads);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateOlderProfilesDownloadByDefaultAndRespectNewOptOutAcrossRestarts()
    {
        using var f = new UpdateFixture();
        var path = Path.Combine(f.Dir.FullName, "settings.json");
        File.WriteAllText(path, """{"Theme":"Dark","StartPage":"Dashboard","AutoUpdates":true}""");
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, $"QuantumOps {f.Version} is ready"));
            Assert.Equal(1, f.Downloads);
            Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Auto-download updates").IsChecked = false;
            w.Quit();
            f.Version = UpdateFixture.NextVersion(2);
            w = OpenUpdates(f);
            await Until(() => Has(w, $"{f.Version} is available"));
            Assert.Equal(1, f.Downloads);
            Assert.Equal("Dark", new AppPreferences(path).Value.Theme);
            Assert.False(new AppPreferences(path).Value.DownloadUpdates);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateShowsNotesAndHonorsSkipReminderAndManualOverride()
    {
        using var f = new UpdateFixture();
        new AppPreferences(Path.Combine(f.Dir.FullName, "settings.json")).Save(new(DownloadUpdates: false));
        var w = OpenUpdates(f);
        try
        {
            await Until(() => BadgeCount(w, "Updates") == 1);
            Assert.Equal(1, f.Checks);
            Assert.Equal(0, f.Downloads);
            Assert.True(Has(w, f.Notes));
            Press(w, "Remind me tomorrow");
            Assert.Equal(0, BadgeCount(w, "Updates"));
            w.Quit();
            w = OpenUpdates(f);
            await Until(() => Has(w, "Reminder set"));
            Press(w, "Save & check");
            await Until(() => BadgeCount(w, "Updates") == 1);
            Find<Expander>(w).Single(e => e.Header?.ToString() == $"What's new in {f.Version}").IsExpanded = true;
            await Until(() => Assert.Single(Buttons(w, "Skip version")).IsEffectivelyVisible);
            Press(w, "Skip version");
            w.Quit();
            w = OpenUpdates(f);
            await Until(() => Has(w, $"Skipping {f.Version}"));
            Assert.Equal(0, BadgeCount(w, "Updates"));
            f.Version = UpdateFixture.NextVersion(2);
            w.Quit();
            w = OpenUpdates(f);
            await Until(() => Has(w, $"{f.Version} is available"));
            var cadence = Find<ComboBox>(w).Single(c => c.Items.Contains("Weekly"));
            cadence.SelectedItem = "Weekly";
            await Until(() => Has(w, $"{f.Version} is available"));
            Assert.True(new AppPreferences(Path.Combine(f.Dir.FullName,"settings.json")).Value.WeeklyUpdates);
            cadence.SelectedItem = "Manual";
            var checks = f.Checks;
            w.Quit();
            w = OpenUpdates(f);
            Assert.Equal(checks, f.Checks);
            Press(w, "Save & check");
            await Until(() => f.Checks == checks + 1);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateDownloadsWithoutInstallingAndRecoversFromFailedHandoff()
    {
        using var f = new UpdateFixture();
        if (OperatingSystem.IsLinux()) f.Bytes = UpdateFixture.Archive();
        int starts = 0;
        bool closed = false;
        var installer = new UpdateInstaller(_ => ++starts > 1, f.LinuxApp(), UnsignedFixture);
        var w = OpenUpdates(f, installer);
        w.Closed += (_, _) => closed = true;
        try
        {
            await Until(() => Has(w, $"QuantumOps {f.Version} is ready"));
            Assert.Equal("GitHub", Find<TextBox>(w).Single(t => t.Watermark == "HTTPS address or shared folder").Text);
            Assert.Equal("Daily", Find<ComboBox>(w).Single(c => c.Items.Contains("Weekly")).SelectedItem);
            Assert.True(Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Auto-download updates").IsChecked);
            Assert.Equal(0, starts);
            Assert.Equal(1, f.Downloads);
            Press(w, "Update & Restart");
            await Until(() => Has(w, "Update did not finish"));
            Assert.False(Verified(w));
            Assert.False(closed);
            Assert.True(w.IsEnabled);
            Press(w, "Update & Restart");
            await Until(() => closed);
            Assert.Equal(2, starts);
            Assert.Equal(1, f.Downloads);
            var saved = new LocalFile<UpdateHistory>(f.Dir.FullName, "update-history.json");
            Assert.Equal(f.Version, saved.Read()!.Pending);
        }
        finally { if (!closed) w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateRejectsUnsignedReleasesAndReportsOnlySafeDiagnostics()
    {
        using var f = new UpdateFixture { Omit = "updates.json.sig", Notes = Secret };
        var state = new LocalFile<UpdateHistory>(f.Dir.FullName, "update-history.json");
        state.Save(new(Incomplete: f.Version));
        var partial = UpdateClient.PackagePath(f.Dir.FullName, f.Asset) + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(partial)!);
        File.WriteAllText(partial, "incomplete");
        var w = OpenUpdates(f);
        try
        {
            await Until(() => Has(w, "Update blocked"));
            Assert.True(Has(w, "Download interrupted"));
            Assert.False(File.Exists(partial));
            Assert.False(Assert.Single(Buttons(w, "Update & Restart")).IsVisible);
            Assert.False(Has(w, Secret));
            Press(w, "Settings");
            Press(w, "Copy report");
            await Until(() => Has(w, "Report copied"));
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Updates · Untrusted", report);
            Assert.DoesNotContain(Secret, report);
            Assert.DoesNotContain(f.Dir.FullName, report);
        }
        finally { w.Quit(); }
    }
}

public class AutomaticUpdateReleaseTests
{
    // Opt-in release checks supplement the offline fixtures. No installer is executed.
    [Fact]
    public async Task VerifyLocalSignedPackagesAgainstTheEmbeddedPublicKey()
    {
        if (Environment.GetEnvironmentVariable("QUANTUMOPS_TEST_RELEASE") is not { Length: > 0 } dir) return;
        using var client = new UpdateClient();
        var manifest = File.ReadAllBytes(Path.Combine(dir, "updates.json"));
        var signature = File.ReadAllBytes(Path.Combine(dir, "updates.json.sig"));
        var files = client.Authenticate(manifest, signature, AppPreferences.Version).Files;
        using var oldSigner = new UpdateClient(trustedKey: UpdateClient.PublicKey("3.5.1"));
        Assert.Throws<CryptographicException>(() => oldSigner.Authenticate(manifest, signature, AppPreferences.Version));
        Assert.Equal(4, files.Length);
        foreach (var asset in files)
        {
            using var stream = File.OpenRead(Path.Combine(dir, asset.Name));
            Assert.True(await UpdateClient.Matches(stream, asset, TestContext.Current.CancellationToken));
        }
        signature[0] ^= 1;
        Assert.Throws<CryptographicException>(() => client.Authenticate(manifest, signature, AppPreferences.Version));
    }

    [Fact]
    public async Task CheckPublicGitHubWithoutCredentials()
    {
        if (Environment.GetEnvironmentVariable("QUANTUMOPS_TEST_PUBLIC_UPDATES") != "1") return;
        using var client = new UpdateClient();
        var latest = await client.Check(UpdateClient.GitHub, UpdateClient.Platform, TestContext.Current.CancellationToken);
        Assert.True(latest.State is UpdateState.Available or UpdateState.Current, latest.Message);
        var previous = await client.RecoveryPackage(false, TestContext.Current.CancellationToken);
        Assert.Equal(UpdateClient.PreviousRelease, previous.Version);
        Assert.Equal(UpdateClient.Platform, previous.Asset!.Platform);
    }
}
