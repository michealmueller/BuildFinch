using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task ExpoStartsDirectlyAndHomeIsOptIn()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir);
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            Assert.Empty(Buttons(w, "Home"));
            Press(w, "Tools");
            Assert.Single(Buttons(w, "Open Domain Health"));
            Press(w, "Settings");
            Find<CheckBox>(w).Single(c => Equals(c.Content, "Show Home page")).IsChecked = true;
            w.Quit();
            w = Launch(new Vault { Value = Secret }, dir);
            Assert.Single(Buttons(w, "Home"));
            Assert.Single(Buttons(w, "Open Expo"));
            Assert.Empty(Buttons(w, "Builds"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkspaceScaleAndDensityAreIndependentOfLayout(bool workbench)
    {
        var dir = Directory.CreateTempSubdirectory();
        var options = LocalSettings(dir);
        options.Save(options.Value with { Workbench = workbench, Theme = workbench ? "Dark" : "Light" });
        MainWindow Start() => Open(_ => new("expo", "sample-mobile", [Item()]),
            historyFile: Path.Combine(dir.FullName, "downloads.json"));
        var w = Start();
        ComboBox Setting(string item) => Find<ComboBox>(w).Single(c => c.Items.Contains(item));
        double Scale() => ((ScaleTransform)Find<LayoutTransformControl>(w).Single(c => c.Name == "ScaledWorkspace").LayoutTransform!).ScaleX;
        double Caption() => Assert.Single(Buttons(w, "Close window")).Bounds.Height;
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            w.UpdateLayout();
            var caption = Caption();
            Assert.Equal(0.9, Scale());
            Press(w, "Settings");
            Assert.Equal("Compact", Setting("Compact").SelectedItem);
            var compact = Assert.Single(Buttons(w, "Settings")).Height;
            Setting("Compact").SelectedItem = "Comfortable";
            Assert.True(Assert.Single(Buttons(w, "Settings")).Height > compact);
            Setting("90%").SelectedItem = "125%";
            w.UpdateLayout();
            Assert.Equal(1.25, Scale());
            Assert.Equal(caption, Caption());
            NavKey(w, Key.OemMinus);
            Assert.Equal("110%", Setting("90%").SelectedItem);
            NavKey(w, Key.OemPlus);
            Assert.Equal(1.25, Scale());
            NavKey(w, Key.D0);
            Assert.Equal(0.9, Scale());
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            w.MouseWheel(new(300, 200), new(0, -1), modifier);
            Assert.Equal(0.85, Scale());
            Setting("90%").SelectedItem = "75%";
            w.Width = 980;
            w.Height = 615;
            await Until(() => w.Bounds.Width == 980 && w.Bounds.Height == 615);
            w.Position = new Avalonia.PixelPoint(70, 65);
            w.UpdateLayout();
            w.Close();
            w = Start();
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.Equal(0.75, Scale());
            Assert.Equal(980, w.Width);
            Assert.Equal(615, w.Height);
            Assert.Equal(new Avalonia.PixelPoint(70, 65), w.Position);
            Assert.False(LocalSettings(dir).Value.CompactDensity);
            Press(w, "Settings");
            Press(w, "Reset appearance");
            Assert.Equal(0.9, Scale());
            Assert.Equal("Compact", Setting("Compact").SelectedItem);
            Assert.False(LocalSettings(dir).Value.Workbench);
            Setting("90%").SelectedItem = "125%";
            Setting("Classic").SelectedItem = workbench ? "Workbench" : "Classic";
            Press(w, "Builds");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            await Until(() => w.Bounds.Width == w.MinWidth && w.Bounds.Height == w.MinHeight);
            w.UpdateLayout();
            var viewport = Find<ScrollViewer>(w).Single(c => c.Name == "WorkspaceViewport");
            Assert.True(viewport.Extent.Width > viewport.Viewport.Width);
            Assert.True(viewport.Extent.Height > viewport.Viewport.Height);
            Assert.Equal(caption, Caption());
            NavKey(w, Key.D0);
            Assert.Equal(0.9, Scale());
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowStyleIsIndependentOfBuildLayoutAndPersists(bool workbench)
    {
        var dir = Directory.CreateTempSubdirectory();
        var history = Path.Combine(dir.FullName, "downloads.json");
        var settings = Path.Combine(dir.FullName, "settings.json");
        // Profiles created before window styles were introduced also default to Frameless.
        var theme = workbench ? "Dark" : "Light";
        File.WriteAllText(settings, System.Text.Json.JsonSerializer.Serialize(new { Workbench = workbench, Theme = theme }));
        MainWindow LaunchFixture() => Open(_ => new("expo", "sample-mobile", [Item()]), historyFile: history);
        var w = LaunchFixture();
        Button Caption(string name) => Assert.Single(Buttons(w, name + " window"));
        void CheckLayout(bool frameless)
        {
            w.UpdateLayout();
            Assert.Equal(frameless, Caption("Close").IsEffectivelyVisible);
            Assert.Equal(workbench, Find<ListBox>(w).Any(c => c.Name == "WorkbenchBuilds"));
            Assert.True(Assert.Single(Buttons(w, "Command palette")).IsEffectivelyVisible);
            var options = new AppPreferences(settings).Value;
            Assert.Equal(frameless, options.Frameless);
            Assert.Equal(theme, options.Theme);
            Assert.Equal(workbench, options.Workbench);
        }
        void Switch(string style)
        {
            Press(w, "Settings");
            Find<ComboBox>(w).Single(c => c.Items.Contains("Frameless")).SelectedItem = style;
            Press(w, "Builds");
        }
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            CheckLayout(true);
            Click(Caption("Maximize"));
            Assert.Equal(WindowState.Maximized, w.WindowState);
            Click(Caption("Restore"));
            Assert.Equal(WindowState.Normal, w.WindowState);
            Click(Caption("Minimize"));
            Assert.Equal(WindowState.Minimized, w.WindowState);
            w.WindowState = WindowState.Normal;
            Switch("System");
            CheckLayout(false);
            w.Close();
            w = LaunchFixture();
            await Until(() => Has(w, "1 of 1 loaded"));
            CheckLayout(false);
            Switch("Frameless");
            CheckLayout(true);
            Press(w, "Close window");
            Assert.False(w.IsVisible);
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    sealed class WorkbenchClient() : FixtureClient(_ => new("expo", "sample-mobile",
        Enumerable.Range(0, 7).Select(i => Item(Guid.NewGuid().ToString()) with
        {
            Platform = i % 2 == 0 ? "ANDROID" : "IOS",
            Status = i switch { 0 => "ERRORED", 1 => "IN_PROGRESS", _ => "FINISHED" },
            AppBuildVersion = (83 - i).ToString(), AppVersion = "2.4.0",
            CreatedAt = DateTimeOffset.Now.AddMinutes(-11 - i * 18)
        }).ToArray())), IBuildLogSource
    {
        public Task<BuildLog> Logs(string path, string id, CancellationToken ct) => Task.FromResult(new BuildLog(
        [
            new("Preparing project", false) { Phase = "Setup" },
            new("Installing dependencies", false) { Phase = "Install" },
            new("Prebuild complete", false) { Phase = "Prebuild" },
            new("Running Gradle build", false) { Phase = "Gradle" },
            new("Task :app:compileReleaseKotlin FAILED", true) { Phase = "Gradle" },
            LogLine.Parse("Bearer secret-fixture")
        ], false));
    }

    [AvaloniaFact]
    public async Task WorkbenchFiltersInlineFailuresByStage()
    {
        var dir = Directory.CreateTempSubdirectory();
        var prefs = new AppPreferences(Path.Combine(dir.FullName, "settings.json"));
        prefs.Save(new(Theme: "Dark", StartPage: "Builds", Workbench: true));
        var w = new MainWindow(new WorkbenchClient(), appSettings: prefs, store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"), settings: new AlertPreferences(Path.Combine(dir.FullName, "alerts.json")));
        try
        {
            w.Show();
            await Until(() => Has(w, "7 of 7 loaded"));
            Assert.False(Has(w, "Running Gradle build"));
            Assert.Single(Find<TabControl>(w)).SelectedIndex = 1;
            await Until(() => Has(w, "Android compilation") && Has(w, "6 matches"));
            Assert.False(Has(w, "secret-fixture"));
            Assert.Single(Buttons(w, "Copy error"));
            var stages = Find<ListBox>(w).Distinct().Single(c => c.Items.Contains("Gradle"));
            stages.SelectedItem = "Gradle";
            Assert.True(Has(w, "2 matches"));
            Assert.False(Has(w, "Preparing project"));
            Find<CheckBox>(w).Distinct().Single(c => c.Content as string == "Errors only").IsChecked = true;
            Assert.True(Has(w, "1 match ·"));
            Assert.True(Has(w, "compileReleaseKotlin"));
        }
        finally { w.Close(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task WorkbenchSwitchesInPlaceAndPersistsAcrossRestarts()
    {
        var dir = Directory.CreateTempSubdirectory();
        var history = Path.Combine(dir.FullName, "downloads.json");
        Page Sample(int _) => new("expo", "sample-mobile", [Item(), Item("second") with
            { Platform = "IOS", AppBuildVersion = "43", Status = "ERRORED" }]);
        var w = Open(Sample, historyFile: history);
        void Switch(string layout)
        {
            Click(Assert.Single(Buttons(w, "Settings")));
            Find<ComboBox>(w).Single(c => c.Items.Contains("Workbench")).SelectedItem = layout;
            Click(Assert.Single(Buttons(w, "Builds")));
        }
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Assert.Equal(2, Buttons(w, "Details + QR").Length);
            Switch("Workbench");
            var list = Find<ListBox>(w).Single(c => c.Name == "WorkbenchBuilds");
            Assert.Equal(0, list.SelectedIndex);
            list.SelectedIndex = 1;
            Assert.True(Has(w, "Error code"));
            var tabs = Assert.Single(Find<TabControl>(w));
            tabs.SelectedIndex = 1;
            Assert.True(Has(w, "Connect to Expo to view build logs."));
            tabs.SelectedIndex = 2;
            Assert.Single(Buttons(w, "Details + QR"));
            var search = Find<TextBox>(w).Single(c => c.Watermark == "Search builds");
            search.Text = "no-such-build";
            await Until(() => Has(w, "No matches"));
            Assert.Empty(Find<TabControl>(w));
            search.Text = "42";
            await Until(() => Has(w, "1 of 2 loaded"));
            Assert.Equal("42", Assert.IsType<Build>(Assert.IsType<ListBoxItem>(list.SelectedItem).Tag).AppBuildVersion);
            w.Close();
            w = Open(Sample, historyFile: history);
            await Until(() => Has(w, "2 of 2 loaded"));
            Assert.Contains(Find<ListBox>(w), c => c.Name == "WorkbenchBuilds");
            Switch("Classic");
            Assert.Equal(2, Buttons(w, "Details + QR").Length);
            Assert.False(new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Value.Workbench);
        }
        finally { w.Close(); dir.Delete(true); }
    }

    [Theory]
    [InlineData("https://ops.example.com/api", true)]
    [InlineData("http://localhost:5080", true)]
    [InlineData("http://127.0.0.1:5080", true)]
    [InlineData("http://remote.example.com", false)]
    [InlineData("https://user:token@ops.example.com", false)]
    [InlineData("https://ops.example.com?token=abc", false)]
    [InlineData("https://ops.example.com#abc", false)]
    [InlineData("file:///C:/temp", false)]
    [InlineData("", false)]
    public void OldApiAddressIsIgnoredAndRemovedWhenSettingsChange(string value, bool previouslyValid)
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "settings.json");
        try
        {
            var start = previouslyValid ? "Dashboard" : "Builds";
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { Theme = "Dark", StartPage = start, Api = value }));
            var options = new AppPreferences(path);
            Assert.Equal(new AppOptions("Dark", start), options.Value);
            options.Save(options.Value);
            Assert.DoesNotContain("Api", File.ReadAllText(path));
        }
        finally { File.Delete(path); dir.Delete(); }
    }

    [Fact]
    public void SettingsRoundTripAndCorruptionFallback()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "settings.json");
        try
        {
            var prefs = new AppPreferences(path);
            var selected = new AppOptions("Dark", "Dashboard");
            prefs.Save(selected);
            Assert.Equal(selected, new AppPreferences(path).Value);
            Assert.Throws<ArgumentException>(() => prefs.Save(selected with { Theme = "invalid" }));
            Assert.Throws<ArgumentException>(() => prefs.Save(selected with { StartPage = "invalid" }));
            File.WriteAllText(path, "{");
            var fallback = new AppPreferences(path);
            Assert.Equal("System", fallback.Value.Theme);
            Assert.Equal("Dashboard", fallback.Value.StartPage);
            Assert.NotNull(fallback.Warning);
        }
        finally { File.Delete(path); dir.Delete(); }
    }

    [AvaloniaFact]
    public async Task AppearanceChangesLiveAndPersistsAcrossRestarts()
    {
        var dir = Directory.CreateTempSubdirectory();
        var history = Path.Combine(dir.FullName, "history.json");
        var settings = Path.Combine(dir.FullName, "settings.json");
        var w = Open(_ => new("expo", "mobile", [Item()]), historyFile: history);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Settings")));
            var theme = Find<ComboBox>(w).Single(c => c.Items.Contains("Dark"));
            theme.SelectedItem = "Light";
            var surface = Assert.IsType<SolidColorBrush>(w.Background);
            var light = surface.Color;
            var primary = Assert.IsType<SolidColorBrush>(Palette.Get(Palette.Primary));
            var foreground = Assert.IsType<SolidColorBrush>(Palette.Get(Palette.OnPrimary));
            Assert.Equal(Color.Parse("#175BD4"), primary.Color);
            Assert.Equal(Colors.White, foreground.Color);
            theme.SelectedItem = "Dark";
            Assert.NotEqual(light, surface.Color);
            Assert.Equal(Color.Parse("#050C0D"), surface.Color);
            Assert.Equal(Color.Parse("#64E1CF"), primary.Color);
            Assert.Equal(Color.Parse("#041210"), foreground.Color);
            Assert.Equal(ThemeVariant.Dark, w.RequestedThemeVariant);
            Assert.True(Has(w, "Appearance updated"));
            Find<ComboBox>(w).Single(c => c.Items.Contains("Dashboard")).SelectedItem = "Builds";
            Click(Assert.Single(Buttons(w, "Builds")));
            Assert.True(Has(w, "1 of 1 loaded"));
            w.Close();
            w = Open(_ => new("expo", "mobile", [Item()]), historyFile: history, navigateToBuilds: false);
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.Equal(ThemeVariant.Dark, w.RequestedThemeVariant);
            Click(Assert.Single(Buttons(w, "Settings")));
            Find<ComboBox>(w).Single(c => c.Items.Contains("Dark")).SelectedItem = "System";
            Assert.Equal(ThemeVariant.Default, w.RequestedThemeVariant);
        }
        finally { w.Close(); File.Delete(settings); File.Delete(Path.Combine(dir.FullName, "update-journal.json")); dir.Delete(); }
    }

    [AvaloniaFact]
    public async Task ReportOmitsAddressesAndSensitiveProjectData()
    {
        var w = Open(_ => new("expo", "private-name", [Item() with { GitCommitMessage = "secret-commit" }]));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Settings")));
            Click(Assert.Single(Buttons(w, "Run diagnostics")));
            await Until(() => Has(w, "Expo connected"));
            Click(Assert.Single(Buttons(w, "Copy report")));
            await Until(() => Has(w, "Report copied"));
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains(AppPreferences.Version, report);
            Assert.DoesNotContain("private-name", report);
            Assert.DoesNotContain("secret-commit", report);
            Assert.DoesNotContain("local.test", report);
            Assert.DoesNotContain("http", report);
            Click(Assert.Single(Buttons(w, "Download settings")));
            Assert.True(Has(w, "Parallel downloads"));
        }
        finally { w.Close(); }
    }

    [Theory]
    [InlineData("sample", "Sample data")]
    [InlineData("expo", "Expo connected")]
    [InlineData("offline", "Expo unreachable")]
    [InlineData("denied", "Expo access denied")]
    public async Task DiagnosticsCheckBuildAccess(string mode, string expected)
    {
        using var api = new FixtureClient(_ => mode switch
        {
            "offline" => throw new HttpRequestException("private"),
            "denied" => throw new UnauthorizedAccessException(),
            _ => new Page(mode, "test", [])
        });
        Assert.Equal(expected, (await api.Check(TestContext.Current.CancellationToken)).Result);
    }
}
