using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using System.Security.Cryptography;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public class AutomaticUpdateSecurityTests
{
    [Fact]
    public void UpdateKeysHaveDisjointReleaseRanges()
    {
        var local = UpdateClient.PublicKey("3.5.0");
        var hosted = UpdateClient.PublicKey("3.5.2");
        Assert.Equal(local, UpdateClient.PublicKey("3.5.1"));
        Assert.Equal(hosted, UpdateClient.PublicKey("4.0.0"));
        Assert.NotEqual(local, hosted);
        foreach (var pin in new[] { local, hosted })
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(pin, out var consumed);
            Assert.Equal(pin.Length, consumed);
            Assert.Equal(256, key.KeySize);
        }
        Assert.Throws<CryptographicException>(() => UpdateClient.PublicKey("3.5.1-preview"));
        Assert.Throws<CryptographicException>(() => UpdateClient.PublicKey("3.5.1.0"));
    }

    [Theory]
    [InlineData(PublisherStatus.Unsigned, false, true)]
    [InlineData(PublisherStatus.Unsigned, true, false)]
    [InlineData(PublisherStatus.NotApplicable, true, true)]
    [InlineData(PublisherStatus.Verified, true, true)]
    [InlineData(PublisherStatus.Unavailable, false, false)]
    [InlineData(PublisherStatus.Invalid, false, false)]
    [InlineData(PublisherStatus.NotChecked, false, false)]
    public void OnlyExplicitUnsignedResultsAllowCompatibilityMode(object status, bool strict, bool expected) =>
        Assert.Equal(expected, PublisherCheck.Allowed((PublisherStatus)status, strict));

    [Fact]
    public void PublisherMustMatchTheAuthenticatedIdentity()
    {
        using var f = new UpdateFixture { Platform = "win-x64" };
        var asset = f.Asset with { Publisher = new string('B', 64) };
        Assert.Equal(PublisherStatus.Verified, PublisherCheck.Evaluate(asset, new string('b', 64)));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(asset, "unsigned"));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(asset, new string('c', 64)));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(f.Asset, new string('b', 64)));
        Assert.Equal(PublisherStatus.Unsigned, PublisherCheck.Evaluate(f.Asset, "unsigned"));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(f.Asset, "invalid"));
        var mac = asset with { Platform = "osx-arm64", Publisher = "A123456789" };
        const string chain = "Status: signed\n    1. Developer ID Installer: Example (A123456789)\n    2. Apple";
        Assert.Equal(PublisherStatus.Verified, PublisherCheck.Evaluate(mac, PublisherCheck.MacIdentity(0, chain)));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(mac, PublisherCheck.MacIdentity(1, chain)));
        Assert.Equal(PublisherStatus.Invalid, PublisherCheck.Evaluate(mac, "B123456789"));
        Assert.Equal("unsigned", PublisherCheck.MacIdentity(1, "   Status: no signature"));
        Assert.Equal("invalid", PublisherCheck.MacIdentity(1, "unknown output"));
        Assert.False(PublisherCheck.ValidPin(mac with { Publisher = "A123456789\n" }));
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("osx-arm64")]
    public async Task RejectsInvalidPublisherPinsEvenOnSignedListings(string platform)
    {
        using var f = new UpdateFixture { Platform = platform, BeforeSigning = a => a with { Publisher = "invalid" } };
        using var client = f.Client();
        Assert.Equal(UpdateState.Untrusted,
            (await client.Check("GitHub", platform, TestContext.Current.CancellationToken)).State);
        Assert.Equal(0, f.Downloads);
    }

    [Fact]
    public void JournalRetainsVersionsDatesAndRecoveryOutcomesWithoutUntrustedFields()
    {
        using var f = new UpdateFixture();
        var folder = f.Dir.FullName;
        var journal = new UpdateJournal(folder);
        journal.Observe("3.5.0", new(), folder);
        journal.Observe("3.5.0", new(), folder);
        Assert.Equal(UpdateEvent.FirstLaunch, Assert.Single(journal.Entries).Event);
        journal.Observe("3.5.1", new(Pending: "3.5.1"), folder);
        var entry = new UpdateJournal(folder).Entries[0];
        Assert.Equal(UpdateEvent.Installed, entry.Event);
        Assert.Equal("3.5.1", entry.Version);
        Assert.True(entry.Time > DateTimeOffset.UtcNow.AddMinutes(-1));
        var rollback = new UpdateHistory(Pending: "3.5.0", RollbackFrom: "3.5.1");
        Assert.Equal(UpdateState.InstallFailed, rollback.Recovery(new(3, 5, 1)));
        Assert.Equal(UpdateState.Installed, rollback.Recovery(new(3, 5, 0)));
        var marker = Path.Combine(f.Dir.CreateSubdirectory("updates").FullName, "rollback-result.txt");
        File.WriteAllText(marker, "Reinstalled");
        journal.Observe("3.5.1", rollback, folder);
        Assert.Equal(UpdateEvent.Reinstalled, journal.Entries[0].Event);
        Assert.False(File.Exists(marker));
        for (var n = 0; n < 80; n++) journal.Record($"3.5.{n}", UpdateEvent.Ready);
        Assert.False(journal.Record("https://private.example", UpdateEvent.Ready));
        var restored = new UpdateJournal(folder);
        Assert.Equal(UpdateJournal.Limit, restored.Entries.Count);
        Assert.Equal("3.5.79", restored.Entries[0].Version);
        Assert.False(restored.Record("3.5.79", UpdateEvent.Ready));
        File.WriteAllText(Path.Combine(folder, "update-policy.json"), "malformed");
        Assert.True(new UpdateJournal(folder).Strict);
    }

    [Fact]
    public async Task RecoveryRejectsIncompatibleInstallationsBeforeNetworkAccess()
    {
        using var client = new UpdateClient(new Handler(_ => throw new InvalidOperationException()))
            { LastIncompatibleRelease = Version.Parse(UpdateClient.PreviousRelease) };
        Assert.False(client.CanRollBack);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.RecoveryPackage(false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecoveryRejectsModifiedListingAndWrongTargetVersion()
    {
        using var f = new UpdateFixture { RecoveryRequests = true, ChangeSignature = _ => new byte[64] };
        using var client = f.Client();
        await Assert.ThrowsAsync<CryptographicException>(() =>
            client.RecoveryPackage(false, TestContext.Current.CancellationToken));
        f.ChangeSignature = null;
        f.BeforeSigning = a => a with { Name = f.FileName };
        await Assert.ThrowsAsync<CryptographicException>(() =>
            client.RecoveryPackage(true, TestContext.Current.CancellationToken));
        Assert.Equal(0, f.Downloads);
    }

    [Fact]
    public async Task ReleaseInstallerHasExpectedNativePublisherStatus()
    {
        if (Environment.GetEnvironmentVariable("BUILDFINCH_TEST_RELEASE") is not { Length: > 0 } dir) return;
        using var client = new UpdateClient();
        var signed = client.Authenticate(File.ReadAllBytes(Path.Combine(dir, "updates.json")),
            File.ReadAllBytes(Path.Combine(dir, "updates.json.sig")), AppPreferences.Version);
        var file = signed.Files.Single(f => f.Platform == UpdateClient.Platform);
        using var locked = File.OpenRead(Path.Combine(dir, file.Name));
        var status = await PublisherCheck.Inspect(file, locked.Name, TestContext.Current.CancellationToken);
        Assert.Equal(file.Platform == "linux-x64" ? PublisherStatus.NotApplicable :
            file.Publisher == null ? PublisherStatus.Unsigned : PublisherStatus.Verified, status);
    }
}

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task AutomaticUpdateNotifiesOnceAcrossRestartsAndProvidesReviewAndSafeDiagnostics()
    {
        using var f = new UpdateFixture { Notes = Secret };
        var alerts = new List<ActivityItem>();
        var w = OpenUpdates(f, popup: alerts.Add);
        try
        {
            await Until(() => Verified(w));
            Assert.Equal("BuildFinch update ready", Assert.Single(alerts).Title);
            Press(w, "Notifications");
            Press(w, "Review update");
            Assert.Equal("Current page · Update available", NavHelp(w, "Updates"));
            Assert.True(Has(w, "Verified and ready"));
            Press(w, "Settings");
            Press(w, "Copy report");
            await Until(() => Has(w, "Report copied"));
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Signature verified", report);
            Assert.Contains("Size and SHA-256   Verified", report);
            Assert.Contains("Installer publisher", report);
            Assert.DoesNotContain(Secret, report);
            Assert.DoesNotContain(f.Dir.FullName, report);
            w.Quit();
            w = OpenUpdates(f, popup: alerts.Add);
            await Until(() => Verified(w));
            Assert.Single(alerts);
            Assert.Equal(1, f.Downloads);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateMutedDesktopStillShowsInAppAlert()
    {
        using var f = new UpdateFixture();
        new AlertPreferences(Path.Combine(f.Dir.FullName, "notifications.json")).Save(new(Desktop: false));
        var alerts = new List<ActivityItem>();
        var w = OpenUpdates(f, popup: alerts.Add);
        try
        {
            await Until(() => Verified(w));
            Assert.Empty(alerts);
            Press(w, "Notifications");
            Assert.True(Assert.Single(Buttons(w, "Review update")).IsVisible);
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticUpdateStrictPolicyPersistsBlocksAndRechecksBeforeHandoff()
    {
        using var f = new UpdateFixture();
        var probe = PublisherStatus.Unsigned;
        var installer = new UpdateInstaller(_ => throw new Exception("Unexpected launch"),
            inspect: (_, _, _) => Task.FromResult(probe));
        var w = OpenUpdates(f, installer);
        CheckBox Strict() => Find<CheckBox>(w).Single(c => c.Content?.ToString() == "Require a trusted publisher");
        try
        {
            await Until(() => Verified(w));
            Assert.True(Has(w, "Unsigned installer"));
            Strict().IsChecked = true;
            Assert.False(Verified(w));
            Assert.False(Assert.Single(Buttons(w, "Update & Restart")).IsVisible);
            w.Quit();
            w = OpenUpdates(f, installer);
            await Until(() => Has(w, "publisher verification policy"));
            Assert.True(Strict().IsChecked);
            Strict().IsChecked = false;
            await Until(() => Verified(w));
            Assert.Equal(1, f.Downloads);
            probe = PublisherStatus.Invalid;
            Press(w, "Update & Restart");
            await Until(() => Has(w, "publisher verification policy"));
            Assert.False(Verified(w));
            Assert.True(w.IsEnabled);
        }
        finally { w.Quit(); }
    }

    [AvaloniaTheory]
    [InlineData("strict")]
    [InlineData("cancel")]
    [InlineData("launch failure")]
    public async Task AutomaticUpdateRollbackFailurePreservesInstalledState(string reason)
    {
        using var f = new UpdateFixture { Version = AppPreferences.Version, RecoveryRequests = true };
        if (OperatingSystem.IsLinux()) f.Bytes = UpdateFixture.Archive();
        if (reason == "strict") Assert.True(new UpdateJournal(f.Dir.FullName).SetStrict(true));
        var history = new LocalFile<UpdateHistory>(f.Dir.FullName, "update-history.json");
        var before = new UpdateHistory(Skip: UpdateFixture.NextVersion());
        Assert.True(history.Save(before));
        int launches = 0;
        bool inspecting = false;
        var installer = new UpdateInstaller(_ => { launches++; return false; }, f.LinuxApp(),
            async (asset, _, ct) =>
            {
                if (asset.Name.Contains(UpdateClient.PreviousRelease))
                {
                    inspecting = true;
                    if (reason == "strict") return PublisherStatus.Unsigned;
                    if (reason == "cancel") await Task.Delay(Timeout.Infinite, ct);
                }
                return PublisherStatus.Verified;
            });
        var w = OpenUpdates(f, installer);
        try
        {
            await Until(() => Has(w, "Up to date"));
            Press(w, $"Roll back to {UpdateClient.PreviousRelease}");
            if (reason == "cancel")
            {
                await Until(() => inspecting);
                Press(w, "Cancel rollback");
            }
            var message = reason switch
            {
                "cancel" => "Rollback canceled",
                "strict" => "Rollback blocked",
                _ => "Rollback could not start"
            };
            await Until(() => Has(w, message));
            Assert.True(w.IsEnabled && Has(w, "Up to date"));
            Assert.Equal(before, history.Read());
            Assert.Equal(reason == "launch failure" ? 1 : 0, launches);
            Assert.Equal(reason == "cancel" ? UpdateEvent.Canceled : UpdateEvent.RollbackFailed,
                new UpdateJournal(f.Dir.FullName).Entries[0].Event);
        }
        finally { w.Quit(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticUpdateRollbackUsesOnlyPinnedReleasesAndRejectsCorruption(bool corrupt)
    {
        using var f = new UpdateFixture { Version = AppPreferences.Version, RecoveryRequests = true };
        if (OperatingSystem.IsLinux()) f.Bytes = UpdateFixture.Archive();
        if (corrupt) f.Payload = () => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([0]) };
        var starts = new List<System.Diagnostics.ProcessStartInfo>();
        var installer = new UpdateInstaller(p => { starts.Add(p); return true; }, f.LinuxApp(), UnsignedFixture);
        var w = OpenUpdates(f, installer);
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        try
        {
            await Until(() => Has(w, "Up to date"));
            Press(w, $"Roll back to {UpdateClient.PreviousRelease}");
            var state = new LocalFile<UpdateHistory>(f.Dir.FullName, "update-history.json");
            if (corrupt)
            {
                await Until(() => Has(w, "Could not verify the recovery packages"));
                Assert.Empty(starts);
                Assert.Null(state.Read()?.Pending);
                Assert.False(closed);
                return;
            }
            await Until(() => closed);
            Assert.Equal(UpdateClient.PreviousRelease, state.Read()!.Pending);
            Assert.Equal(AppPreferences.Version, state.Read()!.Skip);
            var worker = Assert.Single(starts);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(2, f.Downloads);
                Assert.EndsWith("powershell.exe", worker.FileName);
                Assert.DoesNotContain(f.Dir.FullName, worker.ArgumentList.Last());
                Assert.Contains(UpdateClient.PreviousRelease, worker.Environment["BUILDFINCH_OLD"]);
                Assert.Contains(AppPreferences.Version, worker.Environment["BUILDFINCH_CURRENT"]);
            }
        }
        finally { if (!closed) w.Quit(); }
    }
}
