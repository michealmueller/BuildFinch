using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using ZXing;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("production-apk", "Production")]
    [InlineData("production", "Production")]
    [InlineData(" Dev_CLIENT ", "Development")]
    [InlineData("development", "Development")]
    [InlineData("preview", "Preview")]
    [InlineData("stage", "Staging")]
    [InlineData("staging", "Staging")]
    [InlineData("custom", "Other")]
    [InlineData(null, "Other")]
    public void ProfileDeterminesEnvironmentEvenWhenChannelIsShared(string? profile, string expected)
    {
        Assert.Equal(expected, (Item() with { BuildProfile = profile, Channel = "preview" }).EnvironmentName);
    }

    [Fact]
    public void RealQrPngDecodesToTheExactExpoPage()
    {
        var b = Item() with { PageUrl = $"https://expo.dev/accounts/example-team/projects/sample-mobile/builds/{Item().Id}" };
        var png = MainWindow.QrPng(b);
        Assert.NotNull(png);
        using var bitmap = SKBitmap.Decode(png);
        var pixels = bitmap.Pixels.Select(p => p.Red).ToArray();
        var result = new BarcodeReaderGeneric().Decode(pixels, bitmap.Width, bitmap.Height, RGBLuminanceSource.BitmapFormat.Gray8);
        Assert.Equal(BarcodeFormat.QR_CODE, result.BarcodeFormat);
        Assert.Equal(b.PageUrl, result.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://expo.dev/archive.apk?signature=private")]
    [InlineData("https://other.test/accounts/a/projects/b/builds/demo")]
    [InlineData("https://expo.dev/accounts/a/projects/b/builds/other")]
    [InlineData("https://expo.dev/accounts/a/projects/b/builds/demo?signature=private")]
    public void NeverEncodePrivateMissingOrWrongLinks(string? url)
    {
        Assert.Null(MainWindow.QrPng(Item("demo") with { PageUrl = url }));
    }

    [AvaloniaFact]
    public async Task DetailsShowTheCorrectBuildAndHandleMissingFieldsAfterReopening()
    {
        var first = Item() with { GitCommitHash = "abc123", GitCommitMessage = "Release notes",
            InitiatedBy = "Test user", Channel = "preview", CompletedAt = DateTimeOffset.UnixEpoch.AddMinutes(4) };
        var second = Item("sample") with { PageUrl = null, Expired = true, FileType = null };
        var w = Open(_ => new("expo", "mobile", [first, second]));
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Click(Buttons(w, "Details + QR")[0]);
            Assert.True(Has(w, "Scan to open in Expo"));
            Assert.Contains(Find<Image>(w), i => i.Source != null);
            foreach (var field in new[] { first.Id, "abc123", "Release notes", "Test user", "00:04:00" })
                Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == field);
            Click(Assert.Single(Buttons(w, "Close")));
            Assert.False(Has(w, "Scan to open in Expo"));
            Click(Buttons(w, "Details + QR")[1]);
            Assert.True(Has(w, "No Expo link available"));
            Assert.False(Has(w, "Release notes"));
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == "Expired");
            Click(Assert.Single(Buttons(w, "Close")));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task StarsPersistAcrossWindowsAndCombineWithFilters()
    {
        var dir = Directory.CreateTempSubdirectory();
        var older = Item() with { BuildProfile = "production-apk" };
        var latest = Item("new") with { BuildProfile = "preview" };
        var w = Open(_ => new("expo", "mobile", [older]), store: new Favorites(dir.FullName));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Add favorite")));
            Assert.Single(Buttons(w, "Remove favorite"));
            var json = File.ReadAllText(Assert.Single(dir.GetFiles()).FullName);
            Assert.Contains(older.Id, json);
            Assert.DoesNotContain("expo.dev", json);
            Assert.Empty(new Favorites(dir.FullName).Read("projects/other/builds"));
            w.Close();
            w = Open(_ => new("expo", "mobile", [latest]), store: new Favorites(dir.FullName), saved: older);
            await Until(() => Has(w, "1 of 1 loaded"));
            var env = Find<ComboBox>(w).Single(b => b.Items.Contains("Production"));
            env.SelectedItem = "Production";
            Assert.True(Has(w, "No matches"));
            Assert.Single(Find<CheckBox>(w)).IsChecked = true;
            await Until(() => Has(w, "1 of 1 favorites"));
            Assert.True(Has(w, "production-apk"));
            env.SelectedItem = "Preview";
            Assert.True(Has(w, "0 of 1 favorites"));
            env.SelectedIndex = 0;
            Click(Assert.Single(Buttons(w, "Remove favorite")));
            Assert.True(Has(w, "Star a build"));
            Assert.Empty(new Favorites(dir.FullName).Read("projects/test/builds"));
        }
        finally
        {
            w.Close();
            foreach (var file in dir.GetFiles("*.json")) file.Delete();
            dir.Delete();
        }
    }

    [AvaloniaFact]
    public async Task DamagedPreferencesDoNotBlockBrowsingOrGetOverwritten()
    {
        var dir = Directory.CreateTempSubdirectory();
        var store = new Favorites(dir.FullName);
        store.Set("projects/test/builds", Item().Id, true);
        var file = Assert.Single(dir.GetFiles());
        File.WriteAllText(file.FullName, "invalid");
        var w = Open(_ => new("expo", "mobile", [Item()]), store: store);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.True(Has(w, "Could not read saved favorites"));
            Click(Assert.Single(Buttons(w, "Add favorite")));
            Assert.True(Has(w, "Could not save favorites"));
            Assert.Equal("invalid", File.ReadAllText(file.FullName));
        }
        finally { w.Close(); file.Delete(); dir.Delete(); }
    }
}

