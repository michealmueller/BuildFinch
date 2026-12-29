using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task DiscoverOnFirstConnectPinAndClearDefaultIndependentlyOfRecentProjects()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = ProjectWindow(dir, vault);
        var store = new ProjectStorage(dir.FullName);
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            Assert.False(Has(w, "sample-mobile"));
            var input = Assert.Single(Find<TextBox>(w));
            input.Text = Secret;
            Press(w, "Connect to Expo");
            await Until(() => Buttons(w, "Open project").Length == 2);
            Assert.Null(vault.Value);
            Assert.Empty(input.Text ?? "");
            Assert.Empty(store.Recent());
            var search = Find<TextBox>(w).Single(b => b.Watermark!.StartsWith("Search by account"));
            search.Text = "field-team";
            await Until(() => Buttons(w, "Open project").Length == 1);
            Press(w, "Open project");
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            Press(w, "Settings");
            Press(w, "Make default");
            Assert.Equal(OtherProject, store.Default?.Id);
            await PickProject(w, "sample-mobile");
            await Until(() => ActiveProjectIs(w, "@team/sample-mobile"));
            Assert.Equal(TestProject.Id, store.Recent()[0].Id);
            Assert.Equal(OtherProject, store.Startup.Id);
            w.Quit();
            w = ProjectWindow(dir, vault);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            Press(w, "Settings");
            Press(w, "Use last opened");
            Assert.Null(store.Default);
            await PickProject(w, "sample-mobile");
            await Until(() => ActiveProjectIs(w, "@team/sample-mobile"));
            Assert.Equal(TestProject.Id, store.Startup.Id);
            Press(w, "Settings");
            Press(w, "Make default");
            Press(w, "Forget token");
            await Until(() => !w.IsVisible);
            Assert.Null(store.Default);
            Assert.Empty(store.Recent());
        }
        finally { if (w.IsVisible) w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task OnlyDiscoveredProjectOpensAfterAccessCheckAndRestoresWithoutListingAgain()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        int listed = 0, checkedAccess = 0;
        System.Net.Http.HttpResponseMessage Respond(HttpRequestMessage request)
        {
            if (!Variables(request).TryGetProperty("appId", out var id))
            {
                listed++;
                return DirectoryPage(Account("field-team", OtherProject, "field-app"));
            }
            Assert.Equal(OtherProject, id.GetString());
            if (++checkedAccess == 1) Assert.Null(vault.Value);
            return ProjectPage();
        }
        var w = ProjectWindow(dir, vault, Respond);
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            Assert.Single(Find<TextBox>(w)).Text = Secret;
            Press(w, "Connect to Expo");
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            w.Quit();
            w = ProjectWindow(dir, vault, Respond);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            Assert.Equal(1, listed);
            Assert.Equal(2, checkedAccess);
            Assert.Equal(1, vault.Writes);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task EmptyDirectoryCanCancelAndRetryByIdWithoutSavingUnverifiedToken()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = ProjectWindow(dir, vault, request => Variables(request).TryGetProperty("appId", out _) ?
            ProjectPage() : DirectoryPage());
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            var input = Assert.Single(Find<TextBox>(w));
            input.Text = Secret;
            Press(w, "Connect to Expo");
            await Until(() => Has(w, "No projects found"));
            Press(w, "Back");
            Assert.Empty(input.Text ?? "");
            Assert.Null(vault.Value);
            Press(w, "Choose project");
            var search = Find<TextBox>(w).Single(b => b.Watermark!.StartsWith("Search by account"));
            search.Text = OtherProject;
            await Until(() => Buttons(w, "Open project").Length == 1);
            Press(w, "Open project");
            await Until(() => Has(w, "Enter your Expo token to open"));
            input.Text = Secret;
            Press(w, "Connect to Expo");
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            Assert.Equal(Secret, vault.Value);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Theory]
    [InlineData("example-mobile", "example-mobile")]
    [InlineData("../app:demo", "_app_demo")]
    [InlineData(" ", "Expo")]
    [InlineData("...", "Expo")]
    public void DownloadNameUsesSafeProjectSlug(string slug, string expected)
    {
        var build = Item() with { ProjectSlug = slug, FileType = "apk" };
        Assert.StartsWith(expected + "-Android-", build.FileName);
        Assert.DoesNotContain("/", build.FileName);
        Assert.EndsWith(".apk", build.FileName);
        Assert.True((build with { ProjectSlug = new string('x', 500) }).FileName.Length < 200);
    }

    [Fact]
    public void UpgradeMovesCredentialOnlyAfterReadBackAndForgetCannotResurrectOldValue()
    {
        var old = new Vault { Value = Secret };
        var current = new Vault { FailSave = true };
        var vault = new UpgradingVault(current, old);
        Assert.Throws<IOException>(() => vault.Read());
        Assert.Equal(Secret, old.Value);
        current.FailSave = false;
        Assert.Equal(Secret, vault.Read());
        Assert.Null(old.Value);
        Assert.Equal(Secret, current.Value);
        old.Value = "obsolete";
        Assert.Equal(Secret, vault.Read());
        vault.Forget();
        Assert.Null(vault.Read());
    }

    [Fact]
    public void LegacyProfileRequiresValidScopeAndNeverAssignsRootToArbitraryProject()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new ProjectStorage(dir.FullName);
            var file = new LocalFile<UpgradeProfile>(dir.FullName, UpgradeProfile.FileName);
            Assert.False(storage.Pin(new("../outside", "bad", null)));
            Assert.Equal("", storage.Startup.Id);
            file.Save(new("../other", TestProject.Id));
            Assert.Null(UpgradeProfile.Read(dir.FullName));
            Assert.NotEqual(dir.FullName, storage.Folder(TestProject.Id));
            file.Save(new("org.example", TestProject.Id));
            Assert.Equal(dir.FullName, storage.Folder(TestProject.Id));
            Assert.NotEqual(dir.FullName, storage.Folder(OtherProject));
            file.Save(null);
            new CatalogCache(dir.FullName).Save(TestProject.Key, "demo", DateTimeOffset.UtcNow, [Item()]);
            Assert.Equal(dir.FullName, storage.Folder(TestProject.Id));
            storage.Forget();
            Assert.Equal(dir.FullName, storage.Folder(TestProject.Id));
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("mac")]
    [InlineData("linux")]
    public void MigrateOnlyRecognizedLoginEntries(string platform)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var previous = Path.Combine(dir.FullName, "old");
            var current = Path.Combine(dir.FullName, "new");
            const string oldId = "org.example.buildfinch", exe = "/apps/BuildFinch";
            var entry = LoginStartup.Entry(exe, platform);
            File.WriteAllText(previous, "unrelated");
            LoginStartup.MigrateEntry(previous, current, oldId, exe, platform);
            Assert.False(File.Exists(current));
            File.WriteAllText(previous, entry.Replace("org.buildfinch.desktop", oldId));
            LoginStartup.MigrateEntry(previous, current, oldId, exe, platform);
            Assert.False(File.Exists(previous));
            Assert.Equal(entry, File.ReadAllText(current));
        }
        finally { dir.Delete(true); }
    }
}
