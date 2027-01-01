using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("3.10.14", "win-x64", "Current")]
    [InlineData("3.10.13", "win-x64", "Current")]
    [InlineData("3.10.12", "win-x64", "Current")]
    [InlineData("3.10.11", "win-x64", "Current")]
    [InlineData("3.10.10", "win-x64", "Current")]
    [InlineData("3.10.9", "win-x64", "Current")]
    [InlineData("3.10.8", "win-x64", "Current")]
    [InlineData("3.10.7", "win-x64", "Current")]
    [InlineData("3.10.6", "win-x64", "Current")]
    [InlineData("3.10.5", "win-x64", "Current")]
    [InlineData("3.10.4", "win-x64", "Current")]
    [InlineData("3.10.3", "win-x64", "Current")]
    [InlineData("3.10.2", "win-x64", "Current")]
    [InlineData("3.10.0", "win-x64", "Current")]
    [InlineData("3.9.5", "win-x64", "Current")]
    [InlineData("3.9.4", "win-x64", "Current")]
    [InlineData("3.9.3", "win-x64", "Current")]
    [InlineData("3.9.2", "win-x64", "Current")]
    [InlineData("3.9.1", "win-x64", "Current")]
    [InlineData("3.9.0", "win-x64", "Current")]
    [InlineData("3.8.5", "win-x64", "Current")]
    [InlineData("3.8.4", "win-x64", "Current")]
    [InlineData("3.8.3", "win-x64", "Current")]
    [InlineData("3.8.2", "win-x64", "Current")]
    [InlineData("3.8.1", "win-x64", "Current")]
    [InlineData("3.8.0", "win-x64", "Current")]
    [InlineData("3.7.4", "win-x64", "Current")]
    [InlineData("3.7.3", "win-x64", "Current")]
    [InlineData("3.7.2", "win-x64", "Current")]
    [InlineData("3.7.1", "win-x64", "Current")]
    [InlineData("3.7.0", "win-x64", "Current")]
    [InlineData("3.6.12", "win-x64", "Current")]
    [InlineData("3.6.11", "win-x64", "Current")]
    [InlineData("3.6.10", "win-x64", "Current")]
    [InlineData("3.6.9", "win-x64", "Current")]
    [InlineData("3.6.8", "win-x64", "Current")]
    [InlineData("3.6.7", "win-x64", "Current")]
    [InlineData("3.6.6", "win-x64", "Current")]
    [InlineData("3.6.5", "win-x64", "Current")]
    [InlineData("3.6.4", "win-x64", "Current")]
    [InlineData("3.6.3", "win-x64", "Current")]
    [InlineData("3.6.2", "win-x64", "Current")]
    [InlineData("3.6.1", "win-x64", "Current")]
    [InlineData("3.6.0", "win-x64", "Current")]
    [InlineData("3.5.4", "win-x64", "Current")]
    [InlineData("3.5.3", "win-x64", "Current")]
    [InlineData("3.5.2", "win-x64", "Current")]
    [InlineData("3.5.1", "win-x64", "Current")]
    [InlineData("3.5.0", "win-x64", "Current")]
    [InlineData("3.4.1", "win-x64", "Current")]
    [InlineData("3.4.0", "win-x64", "Current")]
    [InlineData("3.3.2", "win-x64", "Current")]
    [InlineData("3.3.1", "win-x64", "Current")]
    [InlineData("3.3.0", "win-x64", "Current")]
    [InlineData("3.2.0", "win-x64", "Current")]
    [InlineData("3.1.0", "win-x64", "Current")]
    [InlineData("3.0.0", "win-x64", "Current")]
    [InlineData("2.99.99", "win-x64", "Current")]
    [InlineData("3.10.15", "osx-arm64", "Available")]
    [InlineData("8.0.0", "osx-x64", "Available")]
    [InlineData("8.0.0", "linux-x64", "Available")]
    [InlineData("10.0.1", "win-x64", "Available")]
    [InlineData("4.0.0", "linux-arm64", "Unsupported")]
    [InlineData("3.1.0-beta", "win-x64", "Invalid")]
    [InlineData("3.1.0.1", "win-x64", "Invalid")]
    [InlineData("3.0", "win-x64", "Invalid")]
    public async Task UpdatesArePlatformSpecificAndNeverFollowManifestLinks(string version, string platform, string expected)
    {
        using var client = new UpdateClient(new Handler(request =>
        {
            Assert.Equal("https://updates.example/releases/updates.json", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            return Data(new { product = "BuildFinch", version, url = PrivateUrl,
                targets = new[] { "win-x64", "linux-x64", "osx-x64", "osx-arm64" } });
        }));
        var result = await client.Check("https://updates.example/releases/", platform, TestContext.Current.CancellationToken);
        Assert.Equal(expected, result.State.ToString());
        if (expected == "Available")
        {
            var ext = platform.StartsWith("osx") ? "pkg" : platform == "linux-x64" ? "tar.gz" : "msi";
            Assert.Equal($"https://updates.example/releases/BuildFinch-{version}-{platform}.{ext}", result.Package!.AbsoluteUri);
        }
        else Assert.Null(result.Package);
    }

    [Theory]
    [InlineData("http://updates.example")]
    [InlineData("https://user:password@example.com")]
    [InlineData("https://example.com/?token=secret")]
    [InlineData("https://example.com/#anything")]
    [InlineData("relative/location")]
    [InlineData("file:///tmp/releases")]
    [InlineData("")]
    public void UpdateSourceRejectsUnsafeAddresses(string source) => Assert.False(UpdateClient.Valid(source));

    [Theory]
    [InlineData("expired", "Offline")]
    [InlineData("redirect", "Offline")]
    [InlineData("offline", "Offline")]
    [InlineData("timeout", "Timeout")]
    [InlineData("large", "Invalid")]
    [InlineData("other", "Invalid")]
    [InlineData("broken", "Invalid")]
    public async Task UpdateFailuresAreSafeAndNonFatal(string scenario, string expected)
    {
        using var client = new UpdateClient(new Handler(_ => scenario switch
        {
            "timeout" => throw new TaskCanceledException(Secret),
            "offline" => throw new HttpRequestException(Secret),
            "expired" => new(HttpStatusCode.Forbidden),
            "redirect" => new(HttpStatusCode.Redirect),
            "large" => new(HttpStatusCode.OK) { Content = new StringContent(new string('X', 20000)) },
            "other" => Data(new { product = "Other", version = "9.9.9", targets = new[] { "win-x64" } }),
            _ => new(HttpStatusCode.OK) { Content = new StringContent(Secret) }
        }));
        var result = await client.Check("https://updates.example", "win-x64", TestContext.Current.CancellationToken);
        Assert.Equal(expected, result.State.ToString());
        Assert.DoesNotContain(Secret, result.Message);
        Assert.Null(result.Package);
    }

    [Fact]
    public async Task LocalReleaseRequiresMatchingInstallerAndHonorsCancellation()
    {
        var dir = Directory.CreateTempSubdirectory();
        using var client = new UpdateClient();
        try
        {
            Task<UpdateResult> Check() => client.Check(dir.FullName, "win-x64", default);
            Assert.Equal(UpdateState.Offline, (await Check()).State);
            var next = UpdateFixture.NextVersion();
            File.WriteAllText(Path.Combine(dir.FullName,"updates.json"),
                JsonSerializer.Serialize(new { product = "BuildFinch", version = next, targets = new[] { "win-x64" } }));
            Assert.Equal(UpdateState.Invalid, (await Check()).State);
            File.WriteAllText(Path.Combine(dir.FullName, $"BuildFinch-{next}-win-x64.msi"), "");
            var release = await Check();
            Assert.Equal(UpdateState.Available, release.State);
            Assert.Equal(dir.FullName, release.Folder);
            Assert.Null(release.Package);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.Check(dir.FullName, "win-x64", new CancellationToken(true)));
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task AboutShowsOfflineHistoryAndChecksOnLaunchWithOptOutAndManualRetry()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        new LocalFile<string>(dir.FullName, "update-source.json").Save(dir.FullName);
        var manifest = Path.Combine(dir.FullName, "updates.json");
        var rid = UpdateClient.Platform;
        var ext = rid.StartsWith("osx") ? "pkg" : rid.StartsWith("linux") ? "tar.gz" : "msi";
        var current = Version.Parse(AppPreferences.Version);
        var next = new Version(current.Major, current.Minor, current.Build + 1).ToString();
        File.WriteAllText(manifest, JsonSerializer.Serialize(new { product = "BuildFinch", version = next, targets = new[] { rid } }));
        File.WriteAllText(Path.Combine(dir.FullName, $"BuildFinch-{next}-{rid}.{ext}"), "");
        var w = Launch(vault, dir);
        try
        {
            await Until(() => Has(w, "Latest available builds") && BadgeCount(w, "Updates") == 1);
            Press(w, "Updates");
            Assert.True(Has(w, $"{next} is available"));
            Press(w, "About");
            Assert.True(Has(w, "3.10.14  ·  Service alerts and download history"));
            Assert.True(Has(w, "3.10.13  ·  Flatpak desktop integration"));
            Assert.True(Has(w, "3.10.12  ·  Linux AppImage updates"));
            Assert.True(Has(w, "3.10.11  ·  Package inspection and signed checksums"));
            Assert.True(Has(w, "3.10.10  ·  Build details and QR zoom"));
            Assert.True(Has(w, "3.10.9  ·  Faster release builds"));
            Assert.True(Has(w, "3.10.8  ·  Quieter refresh logs"));
            Assert.True(Has(w, "3.10.7  ·  Windows installer dialogs"));
            Assert.True(Has(w, "3.10.6  ·  About BuildFinch"));
            Assert.True(Has(w, "3.10.5  ·  Expo-first workspace"));
            Assert.True(Has(w, "3.10.4  ·  Frameless window"));
            Assert.True(Has(w, "3.10.3  ·  Workbench"));
            Assert.True(Has(w, "3.10.2  ·  Fresh installation"));
            Assert.True(Has(w, "MIT License"));
            Assert.Empty(Buttons(w, "Get update"));
            Assert.True(Has(w, "What’s new in 3.10"));
            Press(w, "Updates");
            Assert.True(Assert.Single(Buttons(w, "Get update")).IsVisible);
            Find<ComboBox>(w).Single(c => c.Items.Contains("Weekly")).SelectedItem = "Manual";
            w.Quit();
            w = Launch(vault, dir);
            await Until(() => Has(w, "Latest available builds"));
            Press(w, "Updates");
            Assert.False(new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Value.AutoUpdates);
            Assert.Equal(0, BadgeCount(w, "Updates"));
            File.WriteAllText(manifest, Secret);
            Press(w, "Save & check");
            await Until(() => Has(w, "Invalid release listing"));
            Press(w, "Settings");
            Press(w, "Copy report");
            await Until(() => Has(w, "Report copied"));
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Updates · Invalid", report);
            Assert.DoesNotContain(dir.FullName, report);
            Assert.DoesNotContain(Secret, report);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ReportIncludesFailedTransferAndOfflineRefreshWithoutPrivateDetails()
    {
        var dir = Directory.CreateTempSubdirectory();
        bool online = true;
        var w = Open(_ => online ? new("expo", "private-name", [Item()]) : throw new HttpRequestException(Secret),
            _ => Task.FromResult<string?>(Path.Combine(dir.FullName, "private.apk")),
            () => new(HttpStatusCode.Gone));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Download");
            await Until(() => Has(w, "Download failed"));
            online = false;
            Press(w, "Refresh");
            await Until(() => Has(w, "Could not load builds"));
            Press(w, "Settings");
            Press(w, "Copy report");
            await Until(() => Has(w, "Report copied"));
            var text = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Download · archive unavailable", text);
            Assert.Contains("Expo · connection failed", text);
            foreach (var secret in new[] { Secret, "private-name", dir.FullName, "private.apk" })
                Assert.DoesNotContain(secret, text);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ChangingUpdateLocationRequiresExplicitSaveAndCanBeCleared()
    {
        var dir = Directory.CreateTempSubdirectory();
        string Local(string name) => Path.Combine(dir.FullName, name);
        File.WriteAllText(Local("updates.json"), """{"product":"BuildFinch","version":"3.0.0","targets":["win-x64"]}""");
        var w = Open(_ => new("expo", "mobile", [Item()]), historyFile: Local("history.json"));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w,"Updates");
            var field = Find<TextBox>(w).Single(t => t.Watermark == "HTTPS address or shared folder");
            field.Text = PrivateUrl;
            Press(w,"Save & check");
            Assert.False(File.Exists(Local("update-source.json")));
            field.Text = dir.FullName;
            Assert.False(File.Exists(Local("update-source.json")));
            Press(w,"Save & check");
            await Until(() => Has(w, "Up to date"));
            var source = new LocalFile<string>(dir.FullName,"update-source.json");
            Assert.Equal(dir.FullName, source.Read());
            field.Text = "";
            Press(w,"Save & check");
            Assert.Equal("", source.Read());
            Assert.True(Has(w,"Choose a release source"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public void DiagnosticLogBoundsEventsAndDoesNotStoreInput()
    {
        var log = new Diagnostics();
        for (int i = 0; i < 20; i++) log.Update(UpdateState.Current);
        log.Connection(new HttpRequestException(Secret, null, HttpStatusCode.Unauthorized));
        log.Download(new(Secret, BuildId, Secret, null, null, "apk", PrivateUrl, DateTimeOffset.Now, DownloadState.Failed, null, Secret));
        log.Download(new(Secret, BuildId, Secret, null, null, "apk", PrivateUrl, DateTimeOffset.Now,
            DownloadState.Failed, null, "Integrity check failed. Destination unchanged."));
        var report = log.Report();
        Assert.Equal(12, report.Split(Environment.NewLine).Length);
        Assert.Contains("access denied", report);
        Assert.Contains("integrity check failed", report);
        Assert.Contains("Download · failed", report);
        foreach (var sensitive in new[] { Secret, BuildId, PrivateUrl }) Assert.DoesNotContain(sensitive, report);
    }

    [Theory]
    [InlineData("Format", "2")]
    [InlineData("ParallelDownloads", "5")]
    [InlineData("Theme", "\"unknown\"")]
    [InlineData("StartPage", "null")]
    [InlineData("Alerts", "{}")]
    [InlineData("Alerts", "null")]
    [InlineData("Token", "\"password\"")]
    [InlineData("Seconds", "1")]
    [InlineData("Muted", "[\"secret\"]")]
    [InlineData("Rules", "[null]")]
    [InlineData("oversize", "null")]
    [InlineData("broken", "null")]
    [InlineData("missing", "null")]
    public void BackupRejectsInvalidFilesBeforeRestore(string field, string value)
    {
        var path = Path.GetTempFileName();
        try
        {
            SettingsBackup.Capture(new(), new(), 2).Export(path);
            var data = JsonNode.Parse(File.ReadAllText(path))!;
            var obj = field is "Muted" or "Seconds" or "Rules" ? data["Alerts"]! : data;
            if (field == "missing") data.AsObject().Remove("CloseToTray");
            else obj[field] = JsonNode.Parse(value);
            File.WriteAllText(path, field == "oversize" ? new string(' ', 65537) : field == "broken" ? "{" : data.ToJsonString());
            Assert.True(Record.Exception(() => SettingsBackup.Read(path)) is JsonException or InvalidDataException);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RestoreRollsBackOnWriteFailureAndPreservesDevicePreferences()
    {
        var dir = Directory.CreateTempSubdirectory();
        using var api = Client(_ => throw new InvalidOperationException());
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var app = new AppPreferences(path);
            app.Save(new(StartHidden:true, CacheBuilds:true));
            var previous = app.Value;
            var manager = new DownloadManager(api, Path.Combine(dir.FullName, "history.json"));
            manager.Configure(1, dir.FullName);
            var backup = SettingsBackup.Capture(new("Light"), new(60), 3);
            Assert.False(backup.Restore(app, new AlertPreferences(dir.FullName), manager));
            Assert.Equal(previous, new AppPreferences(path).Value);
            Assert.Equal(1, manager.Limit);
            Assert.True(backup.Restore(app, new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")), manager));
            Assert.Equal(previous with { Theme = "Light" }, app.Value);
            Assert.Equal(dir.FullName, manager.Folder);
            Assert.Equal(3, manager.Limit);
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task UpgradeReads211ProfileAndRestoresOnlyPortableSettingsAfterConfirmation()
    {
        var dir = Directory.CreateTempSubdirectory();
        string Local(string name) => Path.Combine(dir.FullName, name);
        var vault = new Vault { Value = Secret };
        var key = ExpoClient.Key(TestProject.Id);
        File.WriteAllText(Local("settings.json"),
            """{"Theme":"Dark","StartPage":"Dashboard","CloseToTray":false,"StartHidden":false,"CacheBuilds":false,"SidebarCollapsed":true}""");
        File.WriteAllText(Local("notifications.json"),
            """{"Seconds":60,"Desktop":false,"Rules":[{"Event":"Build failed","Platform":"Android","Environment":"Production"}]}""");
        File.WriteAllText(Local(Uri.EscapeDataString(key) + ".json"), JsonSerializer.Serialize(new[] { BuildId }));
        var history = Local("downloads.json");
        File.WriteAllText(history, JsonSerializer.Serialize(new { Limit = 3, Folder = dir.FullName, History = new[] {
            new { Project = key, BuildId, FileType = "apk", Destination = Local("secret.apk"), State = 4, Platform = "ANDROID" } } }));
        var backup = Local("backup.json");
        var alerts = new AlertPreferences(Local("notifications.json"));
        var w = new MainWindow(Direct(), _ => Task.FromResult<string?>(backup), new Favorites(dir.FullName),
            history, alerts, vault:vault, backupPicker: () => Task.FromResult<string?>(backup));
        w.Show();
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            Assert.Equal(ThemeVariant.Dark, w.RequestedThemeVariant);
            Assert.Equal(TimeSpan.FromMinutes(1), w.RefreshTimer.Interval);
            Assert.True(new AppPreferences(Local("settings.json")).Value.AutoUpdates);
            Press(w, "Settings");
            Press(w, "Export settings");
            Assert.True(Has(w, "Settings exported"));
            var text = File.ReadAllText(backup);
            foreach (var hidden in new[] { Secret, key, BuildId, "secret.apk", "Folder", "CacheBuilds", "Token" })
                Assert.DoesNotContain(hidden, text);
            Assert.True(SettingsBackup.Read(backup).Alerts.Custom);
            var theme = Find<ComboBox>(w).Single(c => c.Items.Contains("Dark"));
            theme.SelectedItem = "Light";
            Press(w, "Restore settings");
            Click(Buttons(w, "Cancel").Single(b => b.IsVisible));
            Assert.Equal(ThemeVariant.Light, w.RequestedThemeVariant);
            SettingsBackup.Capture(new("Dark","About", Frameless: false, InterfaceScale: 85, CompactDensity: false, ShowHome: true), new(120, Desktop:true, Muted:["Other"]), 1).Export(backup);
            Press(w, "Restore settings");
            Press(w, "Apply settings");
            Assert.True(Has(w, "Settings restored"));
            Assert.Equal("Dark", theme.SelectedItem);
            Assert.Equal("System", Find<ComboBox>(w).Single(c => c.Items.Contains("Frameless")).SelectedItem);
            Assert.False(Assert.Single(Buttons(w, "Close window")).IsEffectivelyVisible);
            Assert.Equal(TimeSpan.FromMinutes(2), w.RefreshTimer.Interval);
            Assert.True(alerts.Value.Desktop);
            Assert.False(alerts.Value.Custom);
            Assert.False(alerts.Value.Includes("Other"));
            var restored = new AppPreferences(Local("settings.json")).Value;
            Assert.Equal("About", restored.StartPage);
            Assert.Equal(85, restored.InterfaceScale);
            Assert.False(restored.CompactDensity);
            Assert.True(restored.ShowHome);
            Press(w, "Downloads");
            Assert.Equal(0, Find<ComboBox>(w).Single(c => c.Items.Contains("4")).SelectedIndex);
            using var api = Direct();
            var saved = new DownloadManager(api, history);
            Assert.Equal(BuildId, Assert.Single(saved.History).BuildId);
            Assert.Equal(dir.FullName, saved.Folder);
            Assert.Contains(BuildId, new Favorites(dir.FullName).Read(key));
            Assert.Equal(Secret, vault.Value);
            Assert.Equal(0, vault.Writes);
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
