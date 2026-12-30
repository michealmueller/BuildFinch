using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("1704067200", "Auto", 1704067200000L)]
    [InlineData("1704067200000", "Auto", 1704067200000L)]
    [InlineData("-1000", "Milliseconds", -1000)]
    [InlineData("2024-01-01", "Auto", 1704067200000L)]
    [InlineData("2024-01-01T00:00:00Z", "Auto", 1704067200000L)]
    [InlineData("2024-01-01 01:00:00.123 +01:00", "Date & time", 1704067200123L)]
    public void ConvertsUnixAndIsoDates(string text, string mode, long expected)
    {
        Assert.Equal(expected, MainWindow.ParseTimestamp(text, mode, out _)?.ToUnixTimeMilliseconds());
    }

    [AvaloniaFact]
    public async Task ReleaseSummaryStaysDismissedAndTimeCopiesOnlyTheValue()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            Assert.True(Has(w, $"What’s new in {AppPreferences.Version}"));
            Press(w, "Dismiss");
            w.Quit();
            w = Launch(new Vault(), dir, openExpo: false);
            Assert.Empty(Buttons(w, "Dismiss"));
            Press(w, "Open Timestamp converter");
            Find<TextBox>(w).Single().Text = "2024-01-01T01:00:00+01:00";
            await Until(() => Find<SelectableTextBlock>(w).Single().Text!.Contains("1704067200000"));
            Press(w, "Copy milliseconds");
            Assert.Equal("1704067200000", await w.Clipboard!.TryGetTextAsync());
            Press(w, "Copy UTC");
            Assert.Equal("2024-01-01 00:00:00.000Z", await w.Clipboard!.TryGetTextAsync());
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task HomeCardsOpenOnClickButPinAndClearStayOnHome()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            void Tap(Control target)
            {
                w.UpdateLayout();
                var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), w)!.Value;
                w.MouseMove(point);
                w.MouseDown(point, MouseButton.Left);
                w.MouseUp(point, MouseButton.Left);
            }
            var filter = Assert.Single(Find<TextBox>(w));
            Assert.NotNull(filter.InnerLeftContent);
            var actions = Assert.IsType<Grid>(filter.InnerRightContent);
            var clear = Assert.Single(actions.Children.OfType<Button>());
            var shortcut = Assert.Single(actions.Children.OfType<Border>());
            Assert.Equal(OperatingSystem.IsMacOS() ? "⌘+F" : "Ctrl+F", Assert.IsType<TextBlock>(shortcut.Child).Text);
            Assert.True(shortcut.IsVisible);
            Assert.False(clear.IsVisible);
            filter.Text = "unix";
            await Until(() => clear.IsVisible && Buttons(w, "Open Expo").Length == 0);
            Assert.False(shortcut.IsVisible);
            var pin = Assert.Single(Buttons(w, "Pin Timestamp converter"));
            Assert.Equal("Pin Timestamp converter", ToolTip.GetTip(pin));
            var card = pin.FindLogicalAncestorOfType<Border>()!;
            w.UpdateLayout();
            w.MouseMove(card.TranslatePoint(new Point(10, 30), w)!.Value);
            Assert.True(card.BoxShadow.Count > 0);
            w.MouseMove(filter.TranslatePoint(new Point(10, 10), w)!.Value);
            Assert.Equal(0, card.BoxShadow.Count);
            Tap(pin);
            Assert.Single(Buttons(w, "Unpin Timestamp converter"));
            Tap(clear);
            await Until(() => !clear.IsVisible && Buttons(w, "Open Expo").Length == 1);
            Assert.True(shortcut.IsVisible);
            Assert.True(filter.IsFocused);
            Tap(Find<TextBlock>(w).Single(t => t.Text == "Timestamp converter"));
            Assert.Single(Buttons(w, "Back to Home"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task HomeKeyboardSearchOpensPinnedResultAndRestoresHome()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            Press(w, "Pin Service Monitor");
            foreach (var name in new[] { "Expo", "Service Monitor", "Timestamp converter" })
            {
                var open = Assert.Single(Buttons(w, $"Open {name}"));
                Assert.Equal("Open", Assert.IsType<TextBlock>(open.Content).Text);
            }
            var filter = Assert.Single(Find<TextBox>(w));
            filter.Focus();
            filter.Text = "missing";
            await Until(() => Has(w, "No matching tools"));
            NavKey(w, Key.Enter, false);
            Assert.True(filter.IsFocused);
            NavKey(w, Key.F);
            Assert.Equal("missing", filter.SelectedText);
            filter.Text = "";
            await Until(() => Buttons(w, "Open Service Monitor").Length == 1);
            NavKey(w, Key.Enter, false);
            await Until(() => Has(w, "No services yet"));
            NavKey(w, Key.D0, shift: true);
            Assert.Single(Buttons(w, "Open Expo"));
            Assert.Single(Buttons(w, "Updates"));
            Assert.Empty(Buttons(w, "Builds"));
            Assert.False(w.RefreshTimer.IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task TimestampSupportsPreEpochMillisecondsAndCurrentTimeAfterInvalidInput()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            Press(w, "Open Timestamp converter");
            var input = Assert.Single(Find<TextBox>(w));
            var output = Assert.Single(Find<SelectableTextBlock>(w));
            Assert.Single(Find<ComboBox>(w)).SelectedIndex = 1;
            input.Text = "-1";
            await Until(() => output.Text!.Contains("1969-12-31 23:59:59.999Z"));
            Assert.Contains("Local", output.Text);
            input.Text = "1.5";
            await Until(() => output.Text!.StartsWith("Enter a whole"));
            var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Press(w, "Use current time");
            Assert.InRange(long.Parse(input.Text!), before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Assert.Contains("UTC", output.Text);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public void PinStorageFailureKeepsSessionAndReportsWarning()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var prefs = new AppPreferences(dir.FullName);
            prefs.Save(new(PinnedTools: ["time"]));
            Assert.Contains("Cannot save settings", prefs.Warning);
            Assert.Equal("time", Assert.Single(prefs.Value.PinnedTools!));
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task HomeSearchPinsAndLocalConversionWorkWithoutExpo()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = Launch(vault, dir, openExpo: false);
        try
        {
            await Until(() => Buttons(w, "Open Expo").Length == 1);
            var filter = Assert.Single(Find<TextBox>(w));
            filter.Text = "unknown tool";
            await Until(() => Has(w, "No matching tools"));
            filter.Text = "unix UTC";
            await Until(() => Buttons(w, "Pin Timestamp converter").Length == 1);
            Assert.Empty(Buttons(w, "Open Expo"));
            Press(w, "Pin Timestamp converter");
            Assert.True(Has(w, "Favorite tools"));
            w.Quit();
            w = Launch(vault, dir, openExpo: false);
            await Until(() => Buttons(w, "Unpin Timestamp converter").Length == 1);
            Press(w, "Open Timestamp converter");
            var input = Assert.Single(Find<TextBox>(w));
            var output = Assert.Single(Find<SelectableTextBlock>(w));
            input.Text = "1000";
            await Until(() => output.Text!.Contains("1970-01-01 00:16:40.000Z"));
            Assert.Single(Find<ComboBox>(w)).SelectedIndex = 1;
            await Until(() => output.Text!.Contains("1970-01-01 00:00:01.000Z"));
            input.Text = long.MaxValue.ToString();
            await Until(() => output.Text!.StartsWith("Enter a whole"));
            Press(w, "Back to Home");
            Press(w, "Unpin Timestamp converter");
            Assert.False(Has(w, "Favorite tools"));
            Press(w, "Open Expo");
            await Until(() => Has(w, "Use a personal token"));
            Assert.Single(Find<TextBox>(w)).Text = Secret;
            Press(w, "Back to Home");
            Press(w, "Open Expo");
            await Until(() => Has(w, "Use a personal token"));
            Assert.Empty(Assert.Single(Find<TextBox>(w)).Text ?? "");
            Assert.Equal(0, vault.Writes);
            Assert.False(w.RefreshTimer.IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task SavedExpoSessionWaitsForOpenAndReturnsToFullWidthHome()
    {
        var dir = Directory.CreateTempSubdirectory();
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(StartPage: "Builds"));
        var w = Launch(new Vault { Value = Secret }, dir, openExpo: false);
        try
        {
            Assert.Single(Buttons(w, "Open Expo"));
            Assert.Single(Buttons(w, "Updates"));
            Assert.Empty(Buttons(w, "Builds"));
            Assert.False(w.RefreshTimer.IsEnabled);
            Press(w, "Open Expo");
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.Equal("Current page", NavHelp(w, "Builds"));
            Press(w, "Home");
            Assert.Single(Buttons(w, "Updates"));
            Assert.Empty(Buttons(w, "Builds"));
            Press(w, "Open Timestamp converter");
            Assert.Single(Buttons(w, "Updates"));
            Assert.Empty(Buttons(w, "Builds"));
            NavKey(w, Key.D2);
            Assert.Single(Buttons(w, "Back to Home"));
            Press(w, "Back to Home");
            Press(w, "Open Expo");
            Assert.Equal("Current page", NavHelp(w, "Builds"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ToolboxCanBeOpenedFromExpoAndQuickSearch()
    {
        var w = Open(_ => new("expo", "mobile", [Item()]));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            NavKey(w, Key.D0, shift: true);
            Assert.Single(Buttons(w, "Updates"));
            Assert.Single(Buttons(w, "Builds"));
            Press(w, "Open Expo");
            Assert.Equal("Current page", NavHelp(w, "Dashboard"));
            NavKey(w, Key.K);
            CommandInput(w).Text = "milliseconds";
            await Until(() => Buttons(w, "Run Timestamp converter").Length == 1);
            NavKey(w, Key.Enter, false);
            await Until(() => Buttons(w, "Use current time").Length == 1);
            Press(w, "Back to Tools");
            Assert.Single(Buttons(w, "Open Expo"));
            Assert.True(w.RefreshTimer.IsEnabled);
        }
        finally { w.Quit(); }
    }
}
