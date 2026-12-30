using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public sealed class DiagnosticLogTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    public void Dispose() => root.Delete(true);

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void LogsKeepOnlyKnownOutcomesAcrossRestart()
    {
        var log = new DiagnosticLog(root.FullName);
        var reports = new Diagnostics(log);
        reports.Connection(new HttpRequestException("Bearer fictional-token https://private.example.test/secret"));
        reports.Download(new("private-project", "private-build", "android", null, null, "apk",
            "private-folder", DateTimeOffset.Now, DownloadState.Failed, null, "private-error"));
        reports.Update(UpdateState.IntegrityFailure);
        var file = Assert.Single(DiagnosticLog.Files(root.FullName));
        var text = File.ReadAllText(file.FullName);
        Assert.DoesNotContain("private", text);
        Assert.DoesNotContain("fictional-token", text);
        File.AppendAllText(file.FullName, $"{DateTimeOffset.UtcNow:O} private-version Startup\n" +
            $"{DateTimeOffset.UtcNow:O} 3.10.7 Refresh\n" +
            $"{DateTimeOffset.UtcNow:O} 3.10.7 private-event\nmalformed\n");
        var restored = new DiagnosticLog(root.FullName).Snapshot();
        Assert.Equal([DiagnosticCode.UpdateIntegrityFailure, DiagnosticCode.DownloadFailed, DiagnosticCode.ConnectionFailed],
            restored.Select(e => e.Code));
        Assert.All(restored, entry => Assert.Equal(LogSeverity.Error, entry.Message.Severity));
        foreach (var code in Enum.GetValues<DiagnosticCode>()) Assert.NotEmpty(LogMessage.For(code).Text);
    }

    [Fact]
    public void DailyRotationAndCleanupKeepUnrelatedFilesAndBoundStorage()
    {
        var clock = new Clock();
        var log = new DiagnosticLog(root.FullName, clock);
        log.Record(DiagnosticCode.Startup);
        var other = Path.Combine(log.Folder!, "notes.log");
        File.WriteAllText(other, "unchanged");
        var first = Assert.Single(DiagnosticLog.Files(root.FullName));
        using (var stream = File.OpenWrite(first.FullName)) stream.SetLength(DiagnosticLog.DailyBytes);
        log.Record(DiagnosticCode.Shutdown);
        Assert.True(new FileInfo(first.FullName).Length < DiagnosticLog.DailyBytes);
        for (int i = 0; i < 7; i++)
        {
            clock.Now = clock.Now.AddDays(1);
            log.Record(DiagnosticCode.BuildsLoaded);
        }
        Assert.False(File.Exists(first.FullName));
        Assert.Equal(7, log.Snapshot().Length);
        Assert.Equal(7, DiagnosticLog.Files(root.FullName).Count());
        var over = log.MsiPath("upgrade")!;
        using (var stream = File.OpenWrite(over)) stream.SetLength(DiagnosticLog.MsiBytes + 1);
        var reopened = new DiagnosticLog(root.FullName, clock);
        Assert.False(File.Exists(over));
        Assert.Equal(7, reopened.Snapshot().Length);
        Assert.True(PrivacyStorage.Measure(root.FullName)[LocalCategory.Logs] > 0);
        reopened.Clear();
        Assert.Empty(reopened.Snapshot());
        Assert.Empty(DiagnosticLog.Files(root.FullName));
        Assert.Equal("unchanged", File.ReadAllText(other));
    }

    [Fact]
    public void MemoryOnlyAndUnwritableProfilesDoNotBlockInstallationOrTouchSavedLogs()
    {
        var saved = new DiagnosticLog(root.FullName);
        saved.Record(DiagnosticCode.Startup);
        var memory = new DiagnosticLog();
        memory.Record(DiagnosticCode.ConnectionFailed);
        Assert.Equal(DiagnosticCode.ConnectionFailed, Assert.Single(memory.Snapshot()).Code);
        memory.Clear();
        Assert.Null(memory.MsiPath("upgrade"));
        Assert.Equal(DiagnosticCode.Startup, Assert.Single(new DiagnosticLog(root.FullName).Snapshot()).Code);
        var badRoot = Path.Combine(root.FullName, "file");
        File.WriteAllText(badRoot, "unchanged");
        var failed = new DiagnosticLog(badRoot);
        failed.Record(DiagnosticCode.Crash);
        Assert.True(failed.StorageWarning);
        Assert.Single(failed.Snapshot());
        var command = UpdateInstaller.NativeInstaller("win-x64", Path.Combine(root.FullName, "app.msi"), failed);
        Assert.DoesNotContain("/L*V", command.ArgumentList);
    }

    [Fact]
    public void UpgradeAndRollbackUseDistinctPrivateTracesAndMacNeverRequestsMsiLogging()
    {
        var profile = root.CreateSubdirectory("test & spaces").FullName;
        var log = new DiagnosticLog(profile);
        var command = UpdateInstaller.NativeInstaller("win-x64", Path.Combine(profile, "app.msi"), log);
        Assert.Equal("/L*V", command.ArgumentList[^2]);
        Assert.Equal(log.Folder, Path.GetDirectoryName(command.ArgumentList.Last()));
        var rollback = UpdateInstaller.WindowsRecovery(new("win-x64", "older.msi", 10, "AB"),
            new("win-x64", "newer.msi", 10, "CD"), profile, log);
        var traces = new[] { "REMOVE", "RESTORE", "FALLBACK" }
            .Select(step => rollback.Environment["BUILDFINCH_LOG_" + step]).ToArray();
        Assert.Equal(3, traces.Distinct().Count());
        Assert.All(traces, trace => Assert.Equal(log.Folder, Path.GetDirectoryName(trace)));
        Assert.DoesNotContain(profile, rollback.ArgumentList.Last());
        Assert.DoesNotContain("/L*V", UpdateInstaller.NativeInstaller("osx-arm64",
            Path.Combine(profile, "app.pkg"), log).ArgumentList);
    }

    [Theory]
    [InlineData(0, "MsiSuccess")]
    [InlineData(1602, "MsiCanceled")]
    [InlineData(1603, "MsiFailed")]
    [InlineData(3010, "MsiReboot")]
    public void MsiSummaryPreserves2803EvenOnSuccessAndNeverCopiesRawLines(int exit, string expected)
    {
        var log = new DiagnosticLog(root.FullName);
        var path = log.MsiPath("upgrade")!;
        File.WriteAllText(path, $"Property: secret-token\nNote: 1: 2803 2: secret-dialog\n" +
            $"The error code is 2803.\nMSI (c) MainEngineThread is returning {exit}\n", System.Text.Encoding.Unicode);
        log.ReadInstallerResults();
        log.ReadInstallerResults();
        var entries = log.Snapshot();
        Assert.Equal(2, entries.Length);
        Assert.Contains(entries, e => e.Code == DiagnosticCode.MsiDialogMissing);
        Assert.Contains(entries, e => e.Code.ToString() == expected);
        Assert.All(entries, e => Assert.DoesNotContain("secret", e.ToString()));
    }
}

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task DiagnosticViewerFiltersCopiesExportsAndClearsWithConfirmation()
    {
        var dir = Directory.CreateTempSubdirectory();
        var output = Path.Combine(dir.FullName, "export.txt");
        var log = new DiagnosticLog(dir.FullName);
        log.Record(DiagnosticCode.Startup);
        log.Record(DiagnosticCode.MsiDialogMissing);
        var w = new MainWindow(new FixtureClient(_ => new("expo", "mobile", [Item()])),
            _ => Task.FromResult<string?>(output), new Favorites(dir.FullName),
            Path.Combine(dir.FullName, "downloads.json"), new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            log: log);
        try
        {
            w.Show();
            Press(w, "Settings");
            Press(w, "Logs & Diagnostics");
            Assert.True(Has(w, "Error 2803"));
            var filter = Find<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Log severity");
            filter.SelectedIndex = 3;
            Assert.False(Has(w, "Application · Started"));
            var search = Find<TextBox>(w).Single(c => AutomationProperties.GetName(c) == "Search diagnostic logs");
            search.Text = "unknown-query";
            await Until(() => Has(w, "No matching events"));
            Assert.False(Assert.Single(Buttons(w, "Export logs")).IsEnabled);
            search.Text = "2803";
            await Until(() => Has(w, "Error 2803"));
            Press(w, "Copy logs");
            await Until(() => Has(w, "Matching events copied"));
            var copied = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Error 2803", copied);
            Assert.DoesNotContain("Application · Started", copied);
            Press(w, "Export logs");
            await Until(() => Has(w, "Matching events exported"));
            Assert.Equal(copied, File.ReadAllText(output));
            Press(w, "Close");
            Press(w, "Privacy Center");
            Press(w, "Clear diagnostic logs");
            Assert.NotEmpty(log.Snapshot());
            Press(w, "Confirm cleanup");
            Assert.Empty(log.Snapshot());
            Assert.True(File.Exists(output));
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
