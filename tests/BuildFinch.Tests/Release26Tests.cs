using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("ANDROID", "apk", "INTERNAL", true)]
    [InlineData("ANDROID", "aab", "STORE", false)]
    [InlineData("IOS", "ipa", "INTERNAL", true)]
    [InlineData("IOS", "ipa", "STORE", false)]
    [InlineData("IOS", "ipa", null, false)]
    [InlineData("IOS", "apk", "INTERNAL", false)]
    [InlineData("IOS", "tar.gz", "INTERNAL", false)]
    [InlineData("ANDROID", null, "INTERNAL", false)]
    public void PhoneInstallationNeedsSupportedFormatAndAvailableBuild(string os, string? format, string? dist, bool expected)
    {
        var b = Item() with { Platform = os, FileType = format, Distribution = dist };
        Assert.Equal(expected, b.Installable);
        Assert.False((b with { Expired = true }).Installable);
        Assert.False((b with { ExpirationDate = DateTimeOffset.UtcNow.AddMinutes(-1) }).Installable);
        Assert.False((b with { Status = "IN_PROGRESS" }).Installable);
    }

    [AvaloniaFact]
    public async Task InstallableFilterCombinesWithSearchAndPlatformAndResets()
    {
        var w = Open(_ => new("expo", "mobile", [Item(), Item("bundle") with { FileType = "aab" },
            Item("adhoc") with { Platform = "IOS", FileType = "ipa", Distribution = "INTERNAL" },
            Item("store") with { Platform = "IOS", FileType = "ipa", Distribution = "STORE" }]));
        try
        {
            await Until(() => Has(w, "4 of 4 loaded"));
            var format = Find<ComboBox>(w).Single(x => x.Items.Contains("Installable"));
            format.SelectedItem = "Installable";
            Assert.True(Has(w, "2 of 4 loaded"));
            Find<ComboBox>(w).Single(x => x.Items.Contains("All platforms")).SelectedItem = "iOS";
            Assert.True(Has(w, "1 of 4 loaded"));
            Assert.Single(Find<TextBox>(w)).Text = "store";
            await Until(() => Has(w, "0 of 4 loaded"));
            format.SelectedItem = "IPA";
            Assert.True(Has(w, "1 of 4 loaded"));
            Click(Assert.Single(Buttons(w, "Details + QR")));
            Assert.True(Has(w, "TestFlight"));
        }
        finally { w.Close(); }
    }

    [Theory]
    [InlineData("http://expo.dev/accounts/a/projects/b/builds/test")]
    [InlineData("https://expo.dev.invalid/accounts/a/projects/b/builds/test")]
    [InlineData("https://user@expo.dev/accounts/a/projects/b/builds/test")]
    [InlineData("https://expo.dev/accounts/a/projects/b/builds/other")]
    [InlineData("https://expo.dev/accounts/a/projects/b/builds/test?key=secret")]
    [InlineData("https://expo.dev/accounts/a/projects/b/builds/test#test")]
    [InlineData("https://expo.dev/accounts/a/builds/test")]
    [InlineData("https://expo.dev/artifacts/test")]
    [InlineData(null)]
    public void BrowserRejectsUnsafeOrUnrelatedBuildPages(string? link)
    {
        var b = Item("test") with { PageUrl = link };
        Assert.Null(b.ExpoPage);
        Assert.Null(MainWindow.QrPng(b));
    }

    [AvaloniaFact]
    public async Task OpenInExpoUsesSelectedBuildAndHandlesBrowserFailure()
    {
        var second = Item("second");
        var opened = new List<Uri>();
        var w = Open(_ => new("expo", "mobile", [Item(), second]), browser: uri =>
        {
            opened.Add(uri);
            return opened.Count == 1 ? Task.FromResult(false) : throw new IOException("private");
        });
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Click(Buttons(w, "Details + QR")[1]);
            var launch = Assert.Single(Buttons(w, "Open in Expo"));
            Click(launch);
            Assert.Equal(second.PageUrl, Assert.Single(opened).AbsoluteUri);
            Assert.True(Has(w, "Could not open the browser"));
            Click(launch);
            Assert.True(launch.IsEnabled);
            Assert.False(Has(w, "private"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task ComparisonTracksChosenIdsAndShowsDifferencesOnly()
    {
        var a = Item("first") with { GitCommitHash = "abcdef", GitCommitMessage = "First commit" };
        var b = Item("second") with { AppBuildVersion = "43", GitCommitMessage = "Second commit" };
        var c = Item("third") with { FileType = "aab", AppBuildVersion = "44" };
        var links = new List<Uri>();
        var w = Open(_ => new("expo", "mobile", [a,b,c]), browser: uri => { links.Add(uri); return Task.FromResult(true); });
        try
        {
            await Until(() => Has(w, "3 of 3 loaded"));
            Click(Assert.Single(Buttons(w, "Compare builds")));
            bool Contains(string value) => Find<SelectableTextBlock>(w).Any(t => t.Text == value);
            Assert.True(Contains("First commit") && Contains("Second commit") && Contains("abcdef"));
            Assert.True(Contains("1.2.3"));
            Find<CheckBox>(w).Single(c => Equals(c.Content, "Differences only")).IsChecked = true;
            Assert.False(Contains("1.2.3"));
            var right = Find<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Second build");
            right.SelectedIndex = 0;
            Assert.True(Has(w, "Choose two different builds"));
            Assert.Empty(Buttons(w, "Open in Expo"));
            right.SelectedIndex = 2;
            Assert.True(Contains("44") && Contains("AAB"));
            Assert.False(Contains("Second commit"));
            Click(Buttons(w, "Open in Expo")[1]);
            Assert.Equal(c.PageUrl, Assert.Single(links).AbsoluteUri);
            Click(Assert.Single(Buttons(w, "Close")));
            Click(Buttons(w, "Details + QR")[1]);
            Click(Assert.Single(Buttons(w, "Compare with…")));
            Click(Buttons(w, "Open in Expo")[0]);
            Assert.Equal(b.PageUrl, links.Last().AbsoluteUri);
            Click(Assert.Single(Buttons(w, "Close")));
            Assert.True(Has(w, "3 of 3 loaded"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task AboutReportsActualVersionAndReturnsToSettings()
    {
        var w = Open(_ => new("expo", "mobile", [Item()]));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.False(Assert.Single(Buttons(w, "Compare builds")).IsEnabled);
            Click(Assert.Single(Buttons(w, "Settings")));
            Assert.True(Find<CheckBox>(w).Single(c => Equals(c.Content, "Keep running when I close the window")).IsEnabled); // Taskbar fallback works without a tray host.
            Assert.False(Assert.Single(Buttons(w, "Check tray")).IsEnabled);
            Click(Assert.Single(Buttons(w, "About BuildFinch")));
            Assert.True(Has(w, $"Version {AppPreferences.Version}"));
            Assert.True(Has(w, "Data and privacy"));
            Click(Assert.Single(Buttons(w, "Back to settings")));
            Assert.True(Has(w, "Appearance"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task TrayIsOptInKeepsPollingRestoresAndExits()
    {
        int calls = 0;
        var w = Open(_ => { calls++; return new("expo", "mobile", [Item()]); }, enableTray: true);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.True(w.TrayAvailable);
            Assert.False(w.CanHideOnClose(WindowCloseReason.WindowClosing));
            Click(Assert.Single(Buttons(w, "Settings")));
            Find<CheckBox>(w).Single(c => Equals(c.Content, "Keep running when I close the window")).IsChecked = true;
            Assert.True(w.CanHideOnClose(WindowCloseReason.WindowClosing));
            Assert.False(w.CanHideOnClose(WindowCloseReason.ApplicationShutdown));
            w.Close();
            Press(w, "Keep running");
            Assert.True(!w.IsVisible || w.WindowState == WindowState.Minimized);
            Assert.True(w.RefreshTimer.IsEnabled);
            await w.AutoRefresh();
            await w.RefreshFromTray();
            Assert.Equal(3, calls);
            w.RestoreFromTray();
            Assert.True(w.IsVisible);
            Assert.Equal(3, calls);
            Assert.True(Has(w, "Preferences"));
            w.SendToTray();
        }
        finally { w.Quit(); }
        Assert.False(w.RefreshTimer.IsEnabled);
        Assert.False(w.IsVisible);
    }
}
