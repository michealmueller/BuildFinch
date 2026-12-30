using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    sealed class FakeTray : ITrayHost
    {
        public bool NativeWindows { get; init; } = true;
        public event Action? Restarted;
        public bool Registered, Fail, Throw;
        public int Adds, Checks, Disposals;
        public string? Tip;
        public NativeMenu? Menu;
        public Action? Show;
        public void Restart()
        {
            Registered = false;
            Restarted?.Invoke();
        }
        public bool Register(NativeMenu menu, Action restore, string tooltip)
        {
            Adds++;
            (Menu, Show, Tip) = (menu, restore, tooltip);
            if (Throw) throw new IOException(Secret);
            return Registered = !Fail;
        }
        public bool Check(string tooltip)
        {
            Checks++;
            Tip = tooltip;
            return Registered;
        }
        public void Dispose() { Registered = false; Disposals++; }
    }

    static AppPreferences LocalSettings(DirectoryInfo dir) => new(Path.Combine(dir.FullName, "settings.json"));

    static async Task<MainWindow> WithTray(DirectoryInfo dir, FakeTray host, Func<Uri, Task<bool>>? browser = null)
    {
        var w = new MainWindow(Direct(), store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            vault: new Vault { Value = Secret }, trayHost: host, browser: browser);
        w.Show();
        await Until(() => Has(w, "Latest available builds"));
        return w;
    }

    [Fact]
    public void IconIdentityFollowsInstallLocationAndIgnoresCasingAndVersion()
    {
        string At(params string[] parts) => Path.Combine(Path.GetTempPath(), Path.Combine(parts));
        var id = WindowsTrayHost.IdentityFor(At("BuildFinch", "BuildFinch.exe"));
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(id, WindowsTrayHost.IdentityFor(At("BUILDFINCH", ".", "buildfinch.exe")));
        Assert.NotEqual(id, WindowsTrayHost.IdentityFor(At("portable", "BuildFinch.exe")));
        Assert.Equal(IntPtr.Size == 8 ? 976 : 956, Marshal.SizeOf<WindowsTrayHost.IconData>());
    }

    [AvaloniaFact]
    public async Task TrayMonitorRetriesWithoutExpoRefreshAndStopsOnExit()
    {
        var host = new FakeTray { Throw = true };
        var menu = new NativeMenu();
        using var tray = new TrayRegistration(host, menu, () => { });
        tray.Start();
        tray.Start();
        Assert.Equal(1, host.Adds);
        Assert.False(tray.Available);
        Assert.Equal(TimeSpan.FromSeconds(10), tray.Timer.Interval);
        Assert.Contains("retrying", tray.Status);
        host.Throw = false;
        tray.Timer.Interval = TimeSpan.FromMilliseconds(10);
        await Until(() => tray.Available);
        Assert.Equal(TimeSpan.FromMinutes(1), tray.Timer.Interval);
        Assert.Equal(1, tray.Recoveries);
        tray.SetTooltip("New project");
        Assert.Equal("New project", host.Tip);
        Assert.Equal(2, host.Adds);
        host.Registered = false;
        tray.Timer.Interval = TimeSpan.FromMilliseconds(10);
        await Until(() => host.Registered);
        Assert.Equal(2, tray.Recoveries);
        Assert.Same(menu, host.Menu);
        Assert.NotNull(tray.LastCheck);
        tray.Dispose();
        tray.Dispose();
        host.Restart();
        tray.Probe();
        Assert.False(tray.Timer.IsEnabled);
        Assert.Equal(3, host.Adds);
        Assert.Equal(1, host.Disposals);
    }

    [AvaloniaFact]
    public async Task ExplorerRestartKeepsSameWindowMenuRefreshAndRestoreAction()
    {
        var dir = Directory.CreateTempSubdirectory();
        var host = new FakeTray();
        var w = await WithTray(dir, host);
        try
        {
            var menu = host.Menu;
            w.SendToTray();
            host.Restart();
            Assert.True(w.TrayAvailable);
            Assert.Same(menu, host.Menu);
            Assert.Equal(2, host.Adds);
            Assert.True(w.RefreshTimer.IsEnabled);
            if (!OperatingSystem.IsLinux()) Assert.False(w.IsVisible);
            host.Show!();
            Assert.True(w.IsVisible);
            Assert.Equal(WindowState.Normal, w.WindowState);
            Assert.Equal(2, host.Adds);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FailedRecoveryRescuesHiddenWindowAndManualCheckUpdatesSafeReport()
    {
        var dir = Directory.CreateTempSubdirectory();
        var host = new FakeTray();
        LocalSettings(dir).Save(new(CloseToTray:true, BackgroundConfirmed:true));
        var w = await WithTray(dir, host);
        try
        {
            w.Close();
            host.Throw = true;
            host.Restart();
            Assert.False(w.TrayAvailable);
            Assert.True(w.IsVisible);
            Assert.Equal(WindowState.Minimized, w.WindowState);
            Assert.True(w.RefreshTimer.IsEnabled);
            w.RestoreFromTray();
            Press(w, "Settings");
            Press(w, "Check tray");
            Assert.True(Has(w, "Unavailable · retrying"));
            Assert.True(Has(w, "retry automatically"));
            host.Throw = false;
            Press(w, "Check tray");
            Assert.True(Has(w, "Windows confirmed registration"));
            Press(w, "Copy report");
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Tray registration   Registered with Windows", report);
            Assert.Contains("Tray recoveries   1", report);
            Assert.Contains("Last tray check", report);
            Assert.DoesNotContain("Last tray check   None", report);
            Assert.DoesNotContain(Secret, report);
            Assert.DoesNotContain(dir.FullName, report);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task WindowsTipSurvivesSettingsFailureAndSuccessfulShortcutDismissesItOnce()
    {
        var dir = Directory.CreateTempSubdirectory();
        List<Uri> calls = [];
        Task<bool> LaunchSettings(Uri url)
        {
            calls.Add(url);
            return calls.Count == 1 ? throw new IOException(Secret) : Task.FromResult(true);
        }
        var w = await WithTray(dir, new(), LaunchSettings);
        try
        {
            Assert.True(Assert.Single(Buttons(w, "Got it")).IsEffectivelyVisible);
            Press(w, "Taskbar settings");
            Assert.True(Has(w, "Right-click the Windows taskbar"));
            Assert.False(LocalSettings(dir).Value.TrayTipDismissed);
            Press(w, "Taskbar settings");
            Assert.True(LocalSettings(dir).Value.TrayTipDismissed);
            w.Quit();
            w = await WithTray(dir, new(), LaunchSettings);
            Assert.DoesNotContain(Buttons(w, "Got it"), b => b.IsEffectivelyVisible);
            Press(w, "Settings");
            Press(w, "Open taskbar settings");
            Assert.Equal(3, calls.Count);
            Assert.All(calls, url => Assert.Equal("ms-settings:taskbar", url.OriginalString));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DismissTipWithoutLaunchingSettingsAndCancelOrConfirmFirstClose()
    {
        var dir = Directory.CreateTempSubdirectory();
        LocalSettings(dir).Save(new(CloseToTray:true));
        var w = await WithTray(dir, new(), _ => throw new InvalidOperationException());
        try
        {
            Press(w, "Got it");
            Assert.True(LocalSettings(dir).Value.TrayTipDismissed);
            Press(w, "Close window");
            w.Close();
            Press(w, "Stay open");
            Assert.True(w.IsVisible);
            Assert.False(LocalSettings(dir).Value.BackgroundConfirmed);
            w.Close();
            NavKey(w, Key.Escape, false);
            Assert.Empty(Buttons(w, "Keep running"));
            w.Close();
            Press(w, "Keep running");
            Assert.True(LocalSettings(dir).Value.BackgroundConfirmed);
            Assert.True(w.RefreshTimer.IsEnabled);
            w.Quit();
            w = await WithTray(dir, new());
            w.Close();
            Assert.Empty(Buttons(w, "Keep running"));
            Assert.True(w.RefreshTimer.IsEnabled);
            if (!OperatingSystem.IsLinux()) Assert.False(w.IsVisible);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task TaskbarSettingPersistsAndBackgroundRefreshContinuesWithoutHiding()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = await WithTray(dir, new());
        try
        {
            Press(w, "Settings");
            var target = Find<ComboBox>(w).Single(c => c.Items.Contains(OperatingSystem.IsMacOS() ? "Dock" : "Taskbar"));
            Assert.False(target.IsEnabled);
            Find<CheckBox>(w).Single(c => Equals(c.Content, "Keep running when I close the window")).IsChecked = true;
            Assert.True(target.IsEnabled);
            target.SelectedIndex = 1;
            Assert.True(LocalSettings(dir).Value.MinimizeToTaskbar);
            w.Close();
            Assert.True(Has(w, "window will minimize"));
            Press(w, "Keep running");
            Assert.True(w.IsVisible);
            Assert.Equal(WindowState.Minimized, w.WindowState);
            Assert.True(w.RefreshTimer.IsEnabled);
            w.RestoreFromTray();
            Assert.Equal(WindowState.Normal, w.WindowState);
            Press(w, "Quit BuildFinch");
            Assert.False(w.RefreshTimer.IsEnabled);
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task NoNativeHostSkipsWindowsGuidanceAndQuitNowStopsRetries()
    {
        var dir = Directory.CreateTempSubdirectory();
        var host = new FakeTray { NativeWindows = false, Fail = true };
        LocalSettings(dir).Save(new(CloseToTray:true));
        var w = await WithTray(dir, host);
        try
        {
            Assert.DoesNotContain(Buttons(w, "Got it"), b => b.IsEffectivelyVisible);
            Press(w, "Settings");
            Assert.False(Assert.Single(Buttons(w, "Open taskbar settings")).IsVisible);
            w.Close();
            Assert.True(Has(w, "window will minimize"));
            Press(w, "Quit now");
            Assert.False(w.RefreshTimer.IsEnabled);
            Assert.Equal(1, host.Disposals);
            Assert.False(LocalSettings(dir).Value.BackgroundConfirmed);
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoginStaysMinimizedIfTaskbarChosenOrRegistrationFails(bool chooseTaskbar)
    {
        var dir = Directory.CreateTempSubdirectory();
        LocalSettings(dir).Save(new(StartHidden:true, MinimizeToTaskbar:chooseTaskbar));
        var host = new FakeTray { Fail = !chooseTaskbar };
        var w = new MainWindow(Direct(), store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            vault: new Vault { Value = Secret }, trayHost: host);
        try
        {
            w.PrepareLogin();
            w.Show();
            await Until(() => w.RefreshTimer.IsEnabled && Buttons(w, "Dashboard").Length == 1);
            Assert.True(w.IsVisible);
            Assert.Equal(WindowState.Minimized, w.WindowState);
            Assert.Equal(chooseTaskbar, w.TrayAvailable);
            Assert.Empty(Buttons(w, "Keep running"));
            w.RestoreFromTray();
            w.Close();
            Assert.Equal(1, host.Disposals);
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public void BackupKeepsDestinationButExcludesDevicePromptsAndReadsOldFormat()
    {
        var dir = Directory.CreateTempSubdirectory();
        using var api = Direct();
        try
        {
            var path = Path.Combine(dir.FullName, "backup.json");
            SettingsBackup.Capture(new(CloseToTray:true, MinimizeToTaskbar:true,
                TrayTipDismissed:true, BackgroundConfirmed:true), new(), 2).Export(path);
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.False(json.ContainsKey("TrayTipDismissed"));
            Assert.False(json.ContainsKey("BackgroundConfirmed"));
            var app = LocalSettings(dir);
            Assert.True(SettingsBackup.Read(path).Restore(app, new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")),
                new DownloadManager(api, Path.Combine(dir.FullName, "history.json"))));
            Assert.True(app.Value.MinimizeToTaskbar);
            Assert.False(app.Value.BackgroundConfirmed);
            Assert.True(json.Remove("MinimizeToTaskbar"));
            File.WriteAllText(path, json.ToJsonString());
            Assert.False(SettingsBackup.Read(path).MinimizeToTaskbar);
        }
        finally { dir.Delete(true); }
    }
}
