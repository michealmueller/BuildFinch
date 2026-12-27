using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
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
