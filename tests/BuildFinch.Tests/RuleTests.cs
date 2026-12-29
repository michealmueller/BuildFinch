using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static readonly AlertRule AndroidRelease = new(AlertRule.Finished, "Android", "Production");

    [Fact]
    public void MultipleMatchingRulesAlertOnceEvenWhenBuildFinishesBetweenPolls()
    {
        var settings = new AlertSettings(Finished: false, Muted: ["Production"], Rules:
            [AndroidRelease, AndroidRelease with { Environment = AlertRule.AnyEnvironment }]);
        var feed = new ActivityFeed();
        var running = Item("job") with { Status = "IN_PROGRESS" };
        Assert.Empty(feed.Observe("a", [running], false, settings));
        var fresh = Item("instant");
        var batch = feed.Observe("a", [fresh, Item("job"), Item("ios") with { Platform = "IOS" },
            Item("failed") with { Status = "ERRORED" }], false, settings);
        Assert.Equal(2, batch.Count);
        Assert.All(batch, alert => Assert.Equal("Build finished", alert.Title));
        Assert.Empty(feed.Observe("a", [fresh], false, settings));
        Assert.False(new AlertSettings(Rules: [AndroidRelease]).Allows(AlertRule.Finished, fresh with { BuildProfile = "preview" }));
    }

    [Fact]
    public void RulesMatchDownloadOutcomeAndWildcards()
    {
        var settings = new AlertSettings(Rules: [new(AlertRule.DownloadFailed, AlertRule.AnyPlatform, "Preview")]);
        var feed = new ActivityFeed();
        var record = new DownloadRecord("project","id","iOS","1","2","ipa","hidden",DateTimeOffset.Now,
            DownloadState.Failed, null, null,"preview");
        Assert.True(feed.Download(record, settings)?.Failure);
        Assert.Null(feed.Download(record with { Profile = "production" }, settings));
        Assert.Null(feed.Download(record with { State = DownloadState.Completed }, settings));
        Assert.Null(feed.Download(record with { State = DownloadState.Canceled }, settings));
        Assert.True((AndroidRelease with { Event = AlertRule.Any }).Matches(AlertRule.New, Item()));
        Assert.False(AndroidRelease.Matches(AlertRule.New, Item()));
    }

    [Fact]
    public void CorruptOrDuplicateRulesAreRejected()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "rules.json");
        try
        {
            var prefs = new AlertPreferences(path);
            Assert.Throws<ArgumentException>(() => prefs.Save(new(Rules: [AndroidRelease, AndroidRelease])));
            Assert.Throws<ArgumentException>(() => prefs.Save(new(Rules: [AndroidRelease with { Platform = "other" }])));
            File.WriteAllText(path, """{"Rules":[null]}""");
            Assert.NotNull(new AlertPreferences(path).Warning);
        }
        finally { File.Delete(path); dir.Delete(); }
    }

    [AvaloniaFact]
    public async Task RuleEditorSavesRejectsDuplicatesAndRestoresStandardPreferences()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "rules.json");
        var prefs = new AlertPreferences(path);
        prefs.Save(new(Desktop: false, Muted: ["Production"]));
        var w = Open(_ => new("expo", "mobile", [Item()]), settings: prefs);
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Notifications")));
            Click(Assert.Single(Buttons(w, "Custom rules")));
            foreach (var option in new[] { "Build completed", "Android", "Production" })
                Find<ComboBox>(w).Single(b => b.Items.Contains(option)).SelectedItem = option;
            var add = Assert.Single(Buttons(w, "Add rule"));
            Click(add);
            Assert.Equal(AndroidRelease, Assert.Single(new AlertPreferences(path).Value.Rules!));
            Click(add);
            Assert.True(Has(w, "already exists"));
            Click(Assert.Single(Buttons(w, "Close")));
            var production = Find<CheckBox>(w).Single(c => Equals(c.Content, "Production"));
            Assert.False(production.IsEnabled);
            Click(Assert.Single(Buttons(w, "Custom rules")));
            Click(Assert.Single(Buttons(w, "Remove")));
            Click(Assert.Single(Buttons(w, "Close")));
            Assert.True(production.IsEnabled);
            Assert.False(production.IsChecked);
            var saved = new AlertPreferences(path).Value;
            Assert.False(saved.Custom);
            Assert.False(saved.Desktop);
            Assert.False(saved.Includes("Production"));
        }
        finally { w.Close(); File.Delete(path); dir.Delete(); }
    }
}
