using System.Net;
using System.Net.Http.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    [AvaloniaTheory]
    [InlineData("FINISHED", true, false, "Build finished")]
    [InlineData("ERRORED", true, false, "Build failed")]
    [InlineData("FINISHED", false, false, "Build finished")]
    [InlineData("FINISHED", true, true, null)]
    public async Task HiddenWindowPollsAndPublishesOnce(string status, bool desktop, bool excluded, string? expected)
    {
        var dir = Directory.CreateTempSubdirectory();
        var settings = new AlertPreferences(Path.Combine(dir.FullName, "alerts.json"));
        settings.Save(new(Desktop: desktop, Rules: excluded ? [new(AlertRule.Finished, "iOS", "Production")] : null));
        var config = new AppPreferences(Path.Combine(dir.FullName, "settings.json"));
        config.Save(new(CloseToTray: true, BackgroundConfirmed: true));
        int polls = 0;
        bool finished = false;
        var api = Client(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/projects")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Catalog([new("test")])) };
            polls++;
            var build = Item() with { Status = finished ? status : "IN_PROGRESS",
                FileType = finished && status == "FINISHED" ? "apk" : null };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Page("expo", "mobile", [build])) };
        });
        var w = new MainWindow(api, store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"), settings: settings,
            appSettings: config, enableTray: true);
        List<Window> popups = [];
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window != w && window.Title == "QuantumOps") popups.Add(window);
        });
        try
        {
            w.Show();
            await Until(() => Has(w, "Building") && polls == 1);
            Assert.Empty(popups);
            w.Close();
            Assert.True(!w.IsVisible || w.WindowState == WindowState.Minimized);
            Assert.True(w.RefreshTimer.IsEnabled);
            // Drive the actual dispatcher timer after hiding. No direct calls to refresh or publish.
            finished = true;
            w.RefreshTimer.Interval = TimeSpan.FromMilliseconds(60);
            await Until(() => polls >= 3 && !Has(w, "Building"));
            Assert.True(!w.IsVisible || w.WindowState == WindowState.Minimized);
            if (desktop && expected != null)
            {
                var popup = Assert.Single(popups);
                Assert.True(popup.IsVisible);
                Assert.False(popup.ShowActivated);
                Assert.True(Has(popup, expected));
                Assert.True(Has(popup, "Android"));
            }
            else Assert.Empty(popups);
            w.RestoreFromTray();
            Assert.True(Has(w, "No builds running or queued"));
            Assert.Equal(expected != null, BadgeCount(w, "Notifications") == 1);
            Click(Assert.Single(Buttons(w, "Notifications")));
            if (expected == null) Assert.True(Has(w, "No notifications yet"));
            else Assert.Single(Find<TextBlock>(w), t => t.Text == expected);
            w.SendToTray();
            w.Quit();
            Assert.False(w.RefreshTimer.IsEnabled);
            Assert.All(popups, p => Assert.False(p.IsVisible));
        }
        finally
        {
            if (w.RefreshTimer.IsEnabled || w.IsVisible) w.Quit();
            dir.Delete(true);
        }
    }
}
