using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input.Platform;
using Avalonia.Headless.XUnit;
using System.Net;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task OverwritingDestinationInvalidatesEarlierChecksumResult()
    {
        var dir = Directory.CreateTempSubdirectory();
        var dest = Path.Combine(dir.FullName, "build.apk");
        byte payload = 0;
        var w = Open(_ => new("expo", "mobile", [Item("one"), Item("two")]), _ => Task.FromResult<string?>(dest),
            () => new(HttpStatusCode.OK) { Content = new ByteArrayContent([80, 75, 3, 4, ++payload]) },
            historyFile: Path.Combine(dir.FullName, "history.json"));
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Click(Buttons(w, "Download")[0]);
            Press(w, "Downloads");
            await Until(() => Has(w, "Local checksum recorded"));
            Press(w, "Verify");
            await Until(() => Has(w, "SHA-256 matches"));
            Press(w, "Builds");
            Click(Buttons(w, "Download")[1]);
            Press(w, "Downloads");
            await Until(() => Buttons(w, "Verify").Length == 2);
            Assert.False(Has(w, "SHA-256 matches"));
            Click(Buttons(w, "Verify")[1]);
            await Until(() => Has(w, "Checksum mismatch"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DownloadHistorySupportsRetryVerifyAndClearWithoutDeletingFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        var dest = Path.Combine(dir.FullName, "build.apk");
        var log = Path.Combine(dir.FullName, "history.json");
        var calls = 0;
        var w = Open(_ => new("expo", "mobile", [Item()]), _ => Task.FromResult<string?>(dest),
            () => ++calls == 1 ? new(HttpStatusCode.Gone) : new(HttpStatusCode.OK)
            { Content = new ByteArrayContent([80, 75, 3, 4]) }, historyFile: log);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Download")));
            await Until(() => Has(w, "Download failed"));
            Click(Assert.Single(Buttons(w, "Downloads")));
            Assert.True(Has(w, "Archive expired"));
            Click(Assert.Single(Buttons(w, "Retry")));
            await Until(() => Has(w, "Local checksum recorded"));
            Assert.Equal(2, calls);
            Assert.Single(Buttons(w, "Download again"));
            Assert.Single(Buttons(w, "Open folder"));
            Press(w, "Copy SHA-256");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 80, 75, 3, 4 }));
            Assert.Equal(hash, await w.Clipboard!.TryGetTextAsync(), ignoreCase: true);
            var status = Find<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Download status");
            status.SelectedItem = "Failed";
            Assert.Empty(Buttons(w, "Verify"));
            Assert.Single(Buttons(w, "Retry"));
            var search = Find<TextBox>(w).Single(c => AutomationProperties.GetName(c) == "Search download history");
            NavKey(w, Avalonia.Input.Key.F);
            Assert.True(search.IsFocused);
            search.Text = "no-match";
            await Until(() => Has(w, "No matching downloads"));
            Assert.False(Buttons(w, "Clear history").Single().IsEnabled);
            search.Text = "BUILD.APK";
            await Until(() => Has(w, "1 of 2 in history"));
            Press(w, "Reset");
            await Until(() => Has(w, "2 in history") && Buttons(w, "Clear history").Single().IsEnabled);
            Click(Assert.Single(Buttons(w, "Verify")));
            await Until(() => Has(w, "SHA-256 matches"));
            File.WriteAllText(dest, "oops");
            File.SetLastWriteTimeUtc(dest, DateTime.UtcNow.AddMinutes(-5));
            Press(w, "Builds");
            Press(w, "Downloads");
            Assert.False(Has(w, "SHA-256 matches"));
            Assert.True(Has(w, "Local checksum recorded"));
            Click(Assert.Single(Buttons(w, "Verify")));
            await Until(() => Has(w, "Checksum mismatch"));
            Click(Assert.Single(Buttons(w, "Clear history")));
            Assert.True(Has(w, "0 in history"));
            Assert.Equal("oops", File.ReadAllText(dest));
            Click(Assert.Single(Buttons(w, "Builds")));
            Assert.True(Has(w, "1 of 1 loaded"));
        }
        finally
        {
            w.Close();
            File.Delete(dest);
            File.Delete(log);
            File.Delete(Path.Combine(dir.FullName, "activity.json"));
            File.Delete(Path.Combine(dir.FullName, "update-journal.json"));
            dir.Delete();
        }
    }

    [AvaloniaFact]
    public async Task CanQueueAnotherBuildWhileDownloadingAndCancelBoth()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Open(_ => new("expo", "mobile", [Item("one"), Item("two")]),
            o => Task.FromResult<string?>(Path.Combine(dir.FullName, o.SuggestedFileName!)),
            () => new(HttpStatusCode.OK) { Content = new StreamContent(new PausedStream([1,2,3,4])) });
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Click(Assert.Single(Buttons(w, "Downloads")));
            Find<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Parallel downloads").SelectedIndex = 0;
            Click(Assert.Single(Buttons(w, "Builds")));
            Click(Buttons(w, "Download")[0]);
            Assert.False(Buttons(w, "Download")[0].IsEnabled);
            Click(Buttons(w, "Download")[1]);
            Click(Assert.Single(Buttons(w, "Downloads")));
            Assert.True(Has(w, "2 in queue"));
            Assert.Equal(2, BadgeCount(w, "Downloads"));
            Assert.True(Has(w, "Queued"));
            Click(Buttons(w, "Pause")[0]);
            Assert.True(Has(w, "Paused"));
            Click(Assert.Single(Buttons(w, "Resume")));
            Click(Buttons(w, "Cancel")[1]);
            Click(Assert.Single(Buttons(w, "Cancel")));
            await Until(() => Has(w, "0 in queue") && Has(w, "2 in history"));
            Assert.Equal(0, BadgeCount(w, "Downloads"));
            Assert.Equal(2, Buttons(w, "Retry").Length);
            Assert.Empty(dir.GetFiles());
        }
        finally { w.Close(); dir.Delete(); }
    }
}
