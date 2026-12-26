using System.Net;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    sealed class FakeLogin : ILoginStartup
    {
        public bool Enabled { get; private set; }
        public bool Fail;
        public void Set(bool enabled)
        {
            if (Fail) throw new IOException();
            Enabled = enabled;
        }
    }

    static CheckBox Check(Window w, string name) => Find<CheckBox>(w).Single(c => Equals(c.Content, name));
    static void Press(Window w, string action) => Click(Assert.Single(Buttons(w, action)));

    [AvaloniaFact]
    public async Task LoginStartupIsOptInReversibleAndOnlyHidesLoginLaunch()
    {
        var dir = Directory.CreateTempSubdirectory();
        var login = new FakeLogin();
        var vault = new Vault { Value = Secret };
        MainWindow Start(bool signIn)
        {
            var win = new MainWindow(Direct(), vault: vault, login: login, enableTray: true,
                historyFile: Path.Combine(dir.FullName, "history.json"), store: new Favorites(dir.FullName),
                settings: new AlertPreferences(Path.Combine(dir.FullName, "alerts.json")));
            if (signIn) win.PrepareLogin();
            win.Show();
            if (!signIn) Press(win, "Open Expo");
            return win;
        }
        var w = Start(false);
        try
        {
            await Until(() => Has(w, "Latest available builds") && Has(w, "sample-mobile"));
            Press(w, "Settings");
            Press(w, "Startup & offline");
            var launch = Check(w, "Launch QuantumOps at login");
            var hide = Check(w, "Start in the tray at login");
            Assert.False(launch.IsChecked);
            Assert.False(hide.IsEnabled);
            login.Fail = true;
            launch.IsChecked = true;
            Assert.False(launch.IsChecked);
            Assert.True(Has(w, "Could not change login"));
            login.Fail = false;
            launch.IsChecked = true;
            Assert.True(login.Enabled);
            hide.IsChecked = true;
            w.Quit();
            w = Start(true);
            await Until(() => w.RefreshTimer.IsEnabled && (!w.IsVisible || w.WindowState == WindowState.Minimized));
            Assert.True(w.RefreshTimer.IsEnabled);
            w.RestoreFromTray();
            Assert.True(w.IsVisible);
            w.Quit();
            w = Start(false);
            await Until(() => Has(w, "Latest available builds") && Has(w, "sample-mobile"));
            Assert.True(w.IsVisible);
            Press(w, "Settings");
            Press(w, "Startup & offline");
            Check(w, "Launch QuantumOps at login").IsChecked = false;
            Assert.False(login.Enabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavedCatalogOnlyOpensOnTransportFailureAndRecovers(bool denied)
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        var w = Launch(vault, dir);
        var file = Path.Combine(new ProjectStorage(dir.FullName).Folder(TestProject.Id), "catalog.json");
        try
        {
            await Until(() => Has(w, "Latest available builds") && Has(w, "sample-mobile"));
            Assert.False(File.Exists(file));
            Press(w, "Settings");
            Press(w, "Startup & offline");
            Check(w, "Keep recent builds for offline browsing").IsChecked = true;
            var stored = File.ReadAllText(file);
            Assert.DoesNotContain(Secret, stored);
            Assert.DoesNotContain(PrivateUrl, stored);
            w.Quit();
            var connected = false;
            w = new MainWindow(Direct(req =>
            {
                Assert.Equal(Secret, req.Headers.Authorization!.Parameter);
                if (connected) return ExpoPage();
                if (denied) return new(HttpStatusCode.Forbidden);
                throw new HttpRequestException();
            }), vault: vault, historyFile: Path.Combine(dir.FullName, "history.json"),
                store: new Favorites(dir.FullName), settings: new AlertPreferences(Path.Combine(dir.FullName, "alerts.json")));
            w.Show();
            Press(w, "Open Expo");
            if (denied)
            {
                await Until(() => Has(w, "Check your token"));
                Assert.False(File.Exists(file));
                Assert.Empty(Buttons(w, "Download"));
                return;
            }
            await Until(() => Has(w, "Offline") && Has(w, "sample-mobile"));
            Assert.False(Assert.Single(Buttons(w, "Download")).IsEnabled);
            Press(w, "Builds");
            Assert.True(Has(w, "1 of 1 loaded"));
            Assert.False(Assert.Single(Buttons(w, "Download")).IsEnabled);
            connected = true;
            Press(w, "Refresh");
            await Until(() => !Has(w, "Offline") && Assert.Single(Buttons(w, "Download")).IsEnabled);
            Press(w, "Settings");
            Press(w, "Startup & offline");
            var option = Check(w, "Keep recent builds for offline browsing");
            option.IsChecked = false;
            Assert.False(File.Exists(file));
            option.IsChecked = true;
            Assert.True(File.Exists(file));
            Press(w, "Close");
            Press(w, "Forget token");
            await Until(() => !w.IsVisible);
            Assert.False(File.Exists(file));
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FavoriteExpirySurvivesRestartAndOpensExactBuildFromHistory()
    {
        var dir = Directory.CreateTempSubdirectory();
        var b = Item() with { ExpirationDate = DateTimeOffset.UtcNow.AddHours(4) };
        List<ActivityItem> alerts = [];
        MainWindow Start() => Open(_ => new("expo", "mobile", [b]), popup: alerts.Add,
            store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "history.json"));
        var w = Start();
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.True(Has(w, "h left"));
            Assert.Empty(alerts);
            Press(w, "Add favorite");
            Assert.Equal(b.Id, Assert.Single(alerts).BuildId);
            w.Quit();
            w = Start();
            await Until(() => BadgeCount(w, "Notifications") == 1);
            await w.AutoRefresh();
            Assert.Single(alerts);
            Press(w, "Notifications");
            Press(w, "View build");
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == b.Id);
            Press(w, "Close");
            Press(w, "Clear notifications");
            w.Quit();
            w = Start();
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Notifications");
            Assert.True(Has(w, "No notifications yet"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task OlderFavoriteIsCheckedAndCanBeResolvedByIdAfterRestart()
    {
        var dir = Directory.CreateTempSubdirectory();
        var b = Item() with { ExpirationDate = DateTimeOffset.UtcNow.AddHours(8) };
        var favorites = new Favorites(dir.FullName);
        favorites.Set("projects/test/builds", b.Id, true);
        var history = Path.Combine(dir.FullName, "history.json");
        var w = Open(_ => new("expo", "mobile", [Item("latest")]), store: favorites, saved: b, historyFile: history);
        try
        {
            await Until(() => BadgeCount(w, "Notifications") == 1);
            w.Quit();
            favorites.Set("projects/test/builds", b.Id, false);
            w = Open(_ => new("expo", "mobile", [Item("latest")]), store: favorites, saved: b, historyFile: history);
            await Until(() => BadgeCount(w, "Notifications") == 1);
            Press(w, "Notifications");
            Press(w, "View build");
            await Until(() => Find<SelectableTextBlock>(w).Any(t => t.Text == b.Id));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ExpiredArchivesAreRemovedFromTrayAndDownloadsEvenWithPollingOff()
    {
        var expired = Item() with { ExpirationDate = DateTimeOffset.UtcNow.AddSeconds(-10) };
        var w = Open(_ => new("expo", "mobile", [expired]), enableTray: true);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Notifications");
            Assert.Single(Find<ComboBox>(w)).SelectedIndex = 0;
            Assert.False(w.RefreshTimer.IsEnabled);
            Press(w, "Builds");
            w.UpdateAvailability();
            Assert.True(Has(w, "Expired"));
            Assert.False(Assert.Single(Buttons(w, "Download")).IsEnabled);
            Assert.False(w.TrayMenu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Latest Android").IsEnabled);
            Press(w, "Dashboard");
            Assert.Empty(Buttons(w, "Download"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task NamedFiltersPersistReplaceApplyResetAndDelete()
    {
        var dir = Directory.CreateTempSubdirectory();
        MainWindow Start() => Open(_ => new("expo", "mobile", [Item(), Item("ios") with { Platform = "IOS" }]),
            historyFile: Path.Combine(dir.FullName, "history.json"));
        var w = Start();
        void SaveAs(string name)
        {
            Press(w, "Saved filters");
            Find<TextBox>(w).Single(t => t.Watermark == "Name this filter").Text = name;
            Press(w, "Save current");
        }
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Find<ComboBox>(w).Single(c => c.Items.Contains("Android")).SelectedItem = "Android";
            Find<ComboBox>(w).Single(c => c.Items.Contains("APK")).SelectedItem = "APK";
            SaveAs("Test");
            Press(w, "Close");
            Find<ComboBox>(w).Single(c => c.Items.Contains("Production")).SelectedItem = "Production";
            Assert.Single(Find<TextBox>(w)).Text = "42";
            SaveAs("TEST");
            Assert.Single(Buttons(w, "Apply"));
            w.Quit();
            w = Start();
            await Until(() => Has(w, "2 of 2 loaded"));
            Press(w, "Saved filters");
            Press(w, "Apply");
            Assert.True(Has(w, "1 of 2 loaded"));
            Assert.Equal("42", Assert.Single(Find<TextBox>(w)).Text);
            Assert.Contains(Find<ComboBox>(w), c => Equals(c.SelectedItem, "Production"));
            Press(w, "Saved filters");
            Press(w, "Reset filters");
            Assert.True(Has(w, "2 of 2 loaded"));
            Press(w, "Saved filters");
            Press(w, "Delete");
            Assert.Empty(Buttons(w, "Apply"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task KeyboardShortcutsNavigateRefreshAndRespectOpenDialog()
    {
        int calls = 0;
        var b = Item() with { GitCommitMessage = "Update camera" };
        var w = Open(_ => { calls++; return new("expo", "mobile", [b]); }, navigateToBuilds: false);
        var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        void KeyDown(Key key, RawInputModifiers modifiers)
        {
            w.KeyPress(key, modifiers, PhysicalKey.None, null);
            w.KeyRelease(key, modifiers, PhysicalKey.None, null);
        }
        try
        {
            await Until(() => Has(w, "Latest available builds") && calls == 1);
            KeyDown(Key.F, mod);
            Assert.True(Assert.Single(Find<TextBox>(w)).IsFocused);
            Press(w, "Details + QR");
            Press(w, "Copy summary");
            await Until(() => Has(w, "Summary copied"));
            Assert.Equal(b.ShareSummary(), await w.Clipboard!.TryGetTextAsync());
            KeyDown(Key.D, mod);
            Assert.True(Has(w, "Scan to open in Expo"));
            KeyDown(Key.Escape, RawInputModifiers.None);
            KeyDown(Key.R, mod);
            await Until(() => calls == 2);
            KeyDown(Key.F5, RawInputModifiers.None);
            await Until(() => calls == 3);
            KeyDown(Key.D, mod);
            Assert.True(Has(w, "Parallel downloads"));
            KeyDown(Key.OemComma, mod);
            Assert.True(Has(w, "Preferences"));
            KeyDown(Key.D4, mod);
            Assert.True(Has(w, "Recent activity"));
            KeyDown(Key.D1, mod);
            Assert.True(Has(w, "Latest available builds"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task TrayCommandsUseCorrectPlatformLinkQrBrowserAndDownloadPicker()
    {
        var android = Item("android");
        var ios = Item("ios") with { Platform = "IOS", FileType = "ipa" };
        Uri? opened = null;
        string? picked = null;
        var w = Open(_ => new("expo", "mobile", [ios, android]),
            picker: options => { picked = options.SuggestedFileName; return Task.FromResult<string?>(null); },
            browser: uri => { opened = uri; return Task.FromResult(true); }, enableTray: true);
        Window? qr = null;
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((win, _) =>
        {
            if (win.Title?.Contains("Scan to open") == true) qr = win;
        });
        static NativeMenuItem FindItem(NativeMenu menu, string text) =>
            menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == text);
        static void Invoke(NativeMenu menu, string text)
        {
            var item = FindItem(menu, text);
            Assert.True(item.IsEnabled);
            ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();
        }
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            var menu = w.TrayMenu!;
            var a = FindItem(menu, "Latest Android").Menu!;
            var i = FindItem(menu, "Latest iOS").Menu!;
            w.SendToTray();
            Invoke(a, "Copy link");
            Assert.Equal(android.PageUrl, await w.Clipboard!.TryGetTextAsync());
            Invoke(i, "Open in Expo");
            Assert.Equal(ios.PageUrl, opened?.AbsoluteUri);
            Invoke(a, "Download APK");
            Assert.Equal(android.FileName, picked);
            Invoke(i, "Show QR code");
            await Until(() => qr != null);
            Assert.Equal(ios.PageUrl, ScanWindow(qr!));
            Assert.True(!w.IsVisible || w.WindowState == WindowState.Minimized);
            Invoke(menu, "Settings");
            Assert.True(w.IsVisible && Has(w, "Preferences"));
        }
        finally { w.Quit(); }
        Assert.False(qr?.IsVisible);
    }
}
