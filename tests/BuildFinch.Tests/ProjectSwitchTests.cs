using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    const string OtherProject = "22222222-3333-4444-8555-666666666666";
    const string OtherBuild = "33333333-4444-4555-8666-777777777777";
    static JsonElement Variables(HttpRequestMessage req)
    {
        Assert.Equal("https://api.expo.dev/graphql", req.RequestUri!.AbsoluteUri);
        Assert.Equal(Secret, req.Headers.Authorization!.Parameter);
        using var json = JsonDocument.Parse(req.Content!.ReadAsStringAsync().Result);
        return json.RootElement.GetProperty("variables").Clone();
    }

    static object Account(string name, string id, string slug, string? cursor = null) =>
        new { name, appsPaginated = new {
            edges = new[] { new { node = new { id, slug } } },
            pageInfo = new { hasNextPage = cursor != null, endCursor = cursor }
        } };

    static HttpResponseMessage DirectoryPage(params object[] accounts) =>
        Data(new { data = new { meActor = new { accounts } } });

    static HttpResponseMessage ProjectPage(string id = OtherProject, bool empty = false) =>
        Data(new { data = new { app = new { byId = new { id, slug = "field-app",
            ownerAccount = new { name = "field-team" },
            builds = empty ? Array.Empty<object>() : [ExpoRow(id: OtherBuild, project: id)] } } } });

    static HttpResponseMessage TwoProjects(HttpRequestMessage request)
    {
        var variables = Variables(request);
        if (variables.TryGetProperty("appId", out var id))
            return id.GetString() == TestProject.Id ? ExpoPage() : ProjectPage();
        return DirectoryPage(Account("team", TestProject.Id, "sample-mobile"),
            Account("field-team", OtherProject, "field-app"));
    }

    static MainWindow ProjectWindow(DirectoryInfo dir, Vault vault,
        Func<HttpRequestMessage,HttpResponseMessage>? responder = null)
    {
        var projects = new ProjectStorage(dir.FullName);
        if (vault.Value != null && projects.Recent().Length == 0)
            projects.Remember(new(TestProject.Id, "sample-mobile", "team"));
        var window = new MainWindow(Direct(responder ?? TwoProjects), vault: vault, enableTray: true,
            store: new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")));
        window.Show();
        Press(window, "Open Expo");
        return window;
    }

    static async Task PickProject(MainWindow w, string term)
    {
        Press(w, "Switch project");
        var box = Find<TextBox>(w).Single(t => t.Watermark?.StartsWith("Search by account") == true);
        box.Text = term;
        await Until(() => Buttons(w, "Open project").Length == 1 && !Buttons(w, "Current").Any());
        Press(w, "Open project");
    }

    [AvaloniaFact]
    public async Task WatchedProjectsAreSessionOnlyAndKeepTheActiveProject()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = ProjectWindow(dir, new Vault { Value = Secret });
        try
        {
            await Until(() => Has(w, "Production   ·   APK"));
            Press(w, "Watch projects");
            await Until(() => Buttons(w, "Start watching").Any(b => b.IsEnabled));
            var options = Find<CheckBox>(w).Where(b => b.Content is string name && name.StartsWith('@')).ToArray();
            Assert.Equal(2, options.Length);
            foreach (var option in options) option.IsChecked = true;
            Press(w, "Start watching");
            await Until(() => Has(w, "@field-team/field-app") && Has(w, "0 active · 1 finished"));
            Assert.True(Has(w, "Project activity"));
            Press(w, "Stop watching");
            Assert.False(Has(w, "@field-team/field-app"));
            Assert.Equal(TestProject.Id, Assert.Single(new ProjectStorage(dir.FullName).Recent()).Id);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public async Task DiscoveryPagesPerAccountAndDeduplicatesProjectIds()
    {
        int calls = 0;
        using var client = Direct(request =>
        {
            calls++;
            var vars = Variables(request);
            if (!vars.TryGetProperty("accountName", out var account))
                return DirectoryPage(Account("team", TestProject.Id, "mobile", "next"),
                    Account("extra", OtherProject, "mobile"), Account("broken", "invalid", "invalid"));
            Assert.Equal("team", account.GetString());
            Assert.Equal("next", vars.GetProperty("after").GetString());
            return Data(new { data = new { account = new { byName = Account("team", OtherProject, "mobile") } } });
        });
        var list = await client.Discover(TestContext.Current.CancellationToken, Secret);
        Assert.Equal(2, calls);
        Assert.Equal(2, list.Length);
        Assert.Contains(list, p => p.Id == OtherProject);
        Assert.Contains(list, p => p.Id == TestProject.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            client.List(TestProject.Key, 0, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RepeatedDiscoveryCursorDoesNotLoop()
    {
        var page = Account("team", TestProject.Id, "mobile", "repeat");
        int calls = 0;
        using var client = Direct(_ => ++calls == 1 ? DirectoryPage(page) :
            Data(new { data = new { account = new { byName = page } } }));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.Discover(TestContext.Current.CancellationToken, Secret));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task OnlyVerifiedProjectsCanFetchAndSwitchingDoesNotRetargetExistingDownloads()
    {
        var token = TestContext.Current.CancellationToken;
        bool wrong = true;
        int archiveRequests = 0;
        using var client = Direct(req =>
        {
            var vars = Variables(req);
            if (vars.TryGetProperty("appId", out _)) return TwoProjects(req);
            var id = vars.GetProperty("id").GetString()!;
            var project = id == BuildId ? TestProject.Id : OtherProject;
            if (wrong) project = project == OtherProject ? TestProject.Id : OtherProject;
            return Data(new { data = new { builds = new { byId = ExpoRow(id: id, project: project) } } });
        }, req =>
        {
            archiveRequests++;
            Assert.Null(req.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent([80,75,3,4,1]) };
        });
        var first = await client.Connect(Secret, token, TestProject.Id);
        var key = ExpoClient.Key(OtherProject);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.List(key, 0, token));
        var second = await client.Switch(OtherProject, token);
        Assert.Equal(key, await client.ProjectPath(token));
        var row = Assert.Single(second.Builds);
        Assert.Equal($"https://expo.dev/accounts/field-team/projects/field-app/builds/{OtherBuild}", row.PageUrl);
        Assert.Contains("field-app", row.ShareSummary());
        Assert.StartsWith("field-app-", row.FileName);
        Assert.Null(await client.Favorite(key, OtherBuild, token));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "app.apk");
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                client.Download(key, row, path, new Progress<TransferProgress>(), token));
            Assert.Equal(0, archiveRequests);
            wrong = false;
            await client.Download(TestProject.Key, first.Builds.Single(), path, new Progress<TransferProgress>(), token);
            Assert.Equal(1, archiveRequests);
            Assert.Equal(key, await client.ProjectPath(token));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task MismatchAndCancellationPreserveOriginalSelection()
    {
        var token = TestContext.Current.CancellationToken;
        using var client = Direct(_ => ExpoPage());
        await client.Connect(Secret, token, TestProject.Id);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.Switch(OtherProject, token));
        Assert.Equal(TestProject.Id, client.ActiveId);
        await Assert.ThrowsAsync<FormatException>(() => client.Switch("../bad", token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Switch(TestProject.Id, new CancellationToken(true)));
        Assert.Equal(TestProject.Key, await client.ProjectPath(token));
    }

    [AvaloniaFact]
    public async Task SwitchResetsFiltersRestoresFavoritesAndRemembersLastSelection()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        var w = ProjectWindow(dir, vault);
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            Press(w, "Builds");
            Press(w, "Add favorite");
            Assert.Single(Find<TextBox>(w)).Text = "production";
            Press(w, "Saved filters");
            Find<TextBox>(w).Single(t => t.Watermark == "Name this filter").Text = "Sample";
            Press(w, "Save current");
            Press(w, "Close");
            await PickProject(w, "field-team");
            await Until(() => ActiveProjectIs(w, "@field-team/field-app") && Has(w, "Latest available builds"));
            Press(w, "Builds");
            Assert.True(string.IsNullOrEmpty(Assert.Single(Find<TextBox>(w)).Text));
            Assert.Single(Buttons(w, "Add favorite"));
            Press(w, "Saved filters");
            Assert.Empty(Buttons(w, "Apply"));
            Press(w, "Close");
            w.Quit();
            w = ProjectWindow(dir, vault);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app") && Has(w, "Latest available builds"));
            await PickProject(w, "sample");
            await Until(() => ActiveProjectIs(w, "@team/sample-mobile") && Has(w, "Latest available builds"));
            Press(w, "Builds");
            Assert.Single(Buttons(w, "Remove favorite"));
            Press(w, "Saved filters");
            Assert.Single(Buttons(w, "Apply"));
            Assert.Equal(0, vault.Writes);
            Assert.DoesNotContain(Secret, File.ReadAllText(Path.Combine(dir.FullName, "projects.json")));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ChooseAtSignInWithoutAccessToDefaultAndOpenEmptyProject()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = ProjectWindow(dir, vault, req =>
        {
            var vars = Variables(req);
            if (!vars.TryGetProperty("appId", out var id))
                return DirectoryPage(Account("field-team", OtherProject, "field-app"));
            return id.GetString() == OtherProject ? ProjectPage(empty: true) : new(HttpStatusCode.Forbidden);
        });
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            Assert.Single(Find<TextBox>(w)).Text = Secret;
            Press(w, "Choose project");
            await Until(() => Has(w, "@field-team/field-app"));
            var box = Find<TextBox>(w).Single(t => t.Watermark?.StartsWith("Search by account") == true);
            box.Text = OtherProject;
            await Until(() => Buttons(w, "Open project").Length == 1);
            Press(w, "Open project");
            await Until(() => Has(w, "No downloadable builds"));
            Assert.Equal(Secret, vault.Value);
            Assert.Equal(OtherProject, new ProjectStorage(dir.FullName).Recent().First().Id);
            Assert.Empty(Buttons(w, "Download"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FailedSwitchLeavesPriorProjectUsableAndManualIdWorksWhenDiscoveryIsUnavailable()
    {
        var dir = Directory.CreateTempSubdirectory();
        var denied = true;
        var w = ProjectWindow(dir, new Vault { Value = Secret }, req =>
        {
            var vars = Variables(req);
            if (!vars.TryGetProperty("appId", out var id)) return new(HttpStatusCode.ServiceUnavailable);
            if (id.GetString() == TestProject.Id) return ExpoPage();
            return denied ? new(HttpStatusCode.Forbidden) : ProjectPage();
        });
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            await PickProject(w, OtherProject);
            await Until(() => Has(w, "Could not open this project"));
            Assert.Equal(TestProject.Id, new ProjectStorage(dir.FullName).Recent().First().Id);
            Press(w, "Close");
            Assert.True(ActiveProjectIs(w, "@team/sample-mobile"));
            Assert.True(Assert.Single(Buttons(w, "Download")).IsEnabled);
            denied = false;
            await PickProject(w, OtherProject);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app") && !Has(w, "Expo projects"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task OfflineRestartUsesTheLastProjectAndDoesNotMixActivityOrDownloadHistory()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        var storage = new ProjectStorage(dir.FullName);
        var key = ExpoClient.Key(OtherProject);
        var record = new DownloadRecord(key, OtherBuild, "Android", "2.0", "12", "apk",
            Path.Combine(dir.FullName, "other.apk"), DateTimeOffset.Now, DownloadState.Failed, null, "Failed");
        var old = record with { Project = TestProject.Key, BuildId = BuildId, Version = "1.0" };
        var feed = new ActivityFeed(storage.Folder(OtherProject));
        feed.Observe("expo/" + key, [], false, new());
        feed.Download(record, new());
        var log = new LocalFile<DownloadLog>(dir.FullName, "downloads.json");
        log.Save(new(2, null, [record, old]));
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(CacheBuilds: true));
        var w = ProjectWindow(dir, vault);
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            Assert.Equal(0, BadgeCount(w, "Notifications"));
            await PickProject(w, OtherProject);
            await Until(() => BadgeCount(w, "Notifications") == 1);
            Press(w, "Downloads");
            Assert.True(Has(w, "1 in history"));
            Assert.True(Has(w, "other.apk"));
            Press(w, "Clear history");
            Assert.Equal(TestProject.Key, Assert.Single(log.Read()!.History).Project);
            w.Quit();
            w = ProjectWindow(dir, vault, _ => throw new HttpRequestException());
            await Until(() => Has(w, "Offline") && ActiveProjectIs(w, "@field-team/field-app"));
            Assert.False(Assert.Single(Buttons(w, "Download")).IsEnabled);
            Press(w, "Details + QR");
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == OtherBuild);
            Assert.DoesNotContain(Find<SelectableTextBlock>(w), t => t.Text == BuildId);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task TraySubmenusRetargetAndOldCommandsAreIgnored()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = ProjectWindow(dir, new Vault { Value = Secret });
        NativeMenu Android() => w.TrayMenu!.Items.OfType<NativeMenuItem>().Single(n => n.Header == "Latest Android").Menu!;
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            var old = Android().Items.OfType<NativeMenuItem>().Single(i => i.Header == "Show QR code");
            await PickProject(w, OtherProject);
            await Until(() => ActiveProjectIs(w, "@field-team/field-app") && !Has(w, "Expo projects"));
            Assert.Contains(Android().Items.OfType<NativeMenuItem>(), i => i.Header == "@field-team/field-app");
            var opened = false;
            using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((_, _) => opened = true);
            ((INativeMenuItemExporterEventsImplBridge)old).RaiseClicked();
            Assert.False(opened);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public void ProjectDataPreservesOldLocationAndClearsEveryCachedCatalogOnForget()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var projects = new ProjectStorage(dir.FullName);
            new LocalFile<string>(dir.FullName, "legacy-project.json").Save(TestProject.Id);
            Assert.Equal(dir.FullName, projects.Folder(TestProject.Id));
            Assert.Throws<FormatException>(() => projects.Folder("../outside"));
            foreach (var id in new[] { TestProject.Id, OtherProject })
            {
                var key = ExpoClient.Key(id);
                var cache = new CatalogCache(projects.Folder(id));
                Assert.True(cache.Save(key, id, DateTimeOffset.Now, [Item()]));
                Assert.NotNull(cache.Read(key));
                Assert.True(projects.Remember(new(id, id, "team")));
            }
            Assert.Equal(2, projects.Recent().Length);
            projects.Forget();
            Assert.Empty(projects.Recent());
            foreach (var id in new[] { TestProject.Id, OtherProject })
                Assert.Null(new CatalogCache(projects.Folder(id)).Read(ExpoClient.Key(id)));
        }
        finally { dir.Delete(true); }
    }
}
