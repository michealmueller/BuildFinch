using System.Net;
using Avalonia;
using Avalonia.Automation;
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
    [AvaloniaFact]
    public async Task HelpTracksCurrentToolAndShortcutsAreSearchable()
    {
        Uri? requested = null;
        var w = Open(_ => new("expo", "mobile", [Item()]), browser: uri =>
        {
            requested = uri;
            return Task.FromResult(true);
        });
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            void Guide(string slug)
            {
                requested = null;
                NavKey(w, Key.F1, false);
                Assert.Equal("https://github.com/michealmueller/BuildFinch/wiki" + slug, requested?.AbsoluteUri);
            }
            Guide("/Expo-Build-Manager");
            Press(w, "Downloads");
            Guide("/Downloads");
            Press(w, "Tools");
            Press(w, "Open Service Monitor");
            Guide("/Service-Monitor");
            Press(w, "Back to Tools");
            Guide("");
            Press(w, "Open Timestamp converter");
            Guide("/Developer-Tools");
            Press(w, "About");
            Press(w, "Keyboard shortcuts");
            var query = Find<TextBox>(w).Single(b => AutomationProperties.GetName(b) == "Search shortcuts");
            query.Text = "unknown shortcut";
            await Until(() => Has(w, "No shortcuts found"));
            query.Text = "F1";
            await Until(() => Has(w, "Open the current guide"));
            NavKey(w, Key.Escape, false);
            Assert.Empty(Buttons(w, "Close"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public void AboutShowsTheOverviewAndPublicLinksWithBrowserFallback()
    {
        const string project = "https://github.com/michealmueller/BuildFinch";
        const string wiki = project + "/wiki";
        Uri? requested = null;
        var w = Open(_ => new("expo", "mobile", [Item()]), browser: uri =>
        {
            requested = uri;
            return Task.FromResult(false);
        });
        try
        {
            Press(w, "About");
            Assert.True(Has(w, "Expo Application Services (EAS)"));
            Press(w, "Help and documentation");
            Assert.Equal(new Uri(wiki), requested);
            Assert.True(Has(w, wiki));
            Press(w, "Source on GitHub");
            Assert.Equal(new Uri(project), requested);
            Assert.True(Has(w, project));
            Assert.False(Has(w, wiki));
        }
        finally { w.Quit(); }
    }

    static void NavKey(Window w, Key key, bool modifier = true, bool shift = false)
    {
        var mod = !modifier ? RawInputModifiers.None : OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        if (shift) mod |= RawInputModifiers.Shift;
        w.KeyPress(key, mod, PhysicalKey.None, null);
        w.KeyRelease(key, mod, PhysicalKey.None, null);
    }

    static string? NavHelp(Window w, string control) => AutomationProperties.GetHelpText(Assert.Single(Buttons(w, control)));
    static TextBox CommandInput(Window w) => Find<TextBox>(w).Single(t => AutomationProperties.GetName(t) == "Command search");
    static string? Connection(Window w) => Find<TextBlock>(w).Single(t => AutomationProperties.GetName(t) == "Connection status").Text;
    static string[] Pages => ["Dashboard", "Builds", "Downloads", "Notifications", "Settings", "Analytics", "Costs", "Favorites", "About"];

    [AvaloniaFact]
    public async Task SystemPagesStayDockedAndWorkWithoutStartingExpo()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        var w = Launch(vault, dir, openExpo: false);
        try
        {
            double SystemTop()
            {
                w.UpdateLayout();
                var top = 0d;
                var bottom = 0d;
                foreach (var name in new[] { "Notifications", "Updates", "Settings", "About" })
                {
                    var button = Assert.Single(Buttons(w, name));
                    Assert.True(button.IsEffectivelyVisible);
                    var y = button.TranslatePoint(default, w)!.Value.Y;
                    if (top == 0) top = y;
                    else Assert.True(y >= bottom - 0.01);
                    bottom = button.TranslatePoint(new Point(0, button.Bounds.Height), w)!.Value.Y;
                }
                return top;
            }
            var dock = SystemTop();
            Assert.Empty(Buttons(w, "Switch project"));
            Assert.Empty(Buttons(w, "Builds"));
            Press(w, "Open Timestamp converter");
            Assert.Equal(dock, SystemTop());
            NavKey(w, Key.U);
            Assert.Equal("Current page", NavHelp(w, "Updates"));
            Assert.Single(Buttons(w, "Save & check"));
            Assert.Empty(Buttons(w, "Back to settings"));
            Press(w, "About");
            Assert.True(Has(w, "Acknowledgments"));
            Assert.True(Has(w, "MIT License"));
            Assert.Empty(Buttons(w, "Save & check"));
            Press(w, "Settings");
            Assert.True(Has(w, "Expo   Not connected"));
            Assert.False(Assert.Single(Buttons(w, "Run diagnostics")).IsEffectivelyVisible);
            Assert.False(Assert.Single(Buttons(w, "Forget token")).IsEffectivelyVisible);
            Press(w, "Notifications");
            Find<ComboBox>(w).Single(c => c.Items.Contains("Every 30 seconds")).SelectedItem = "Every 30 seconds";
            Assert.False(w.RefreshTimer.IsEnabled);
            NavKey(w, Key.K);
            Assert.Empty(Buttons(w, "Run Refresh builds"));
            Assert.Empty(Buttons(w, "Run Switch project"));
            Press(w, "Run Updates");
            Assert.Equal(dock, SystemTop());
            Press(w, "Home");
            Press(w, "Open Expo");
            await Until(() => Has(w, "Latest available builds"));
            Assert.Equal(dock, SystemTop());
            Assert.Single(Buttons(w, "Switch project"));
            Assert.Equal(TimeSpan.FromSeconds(30), w.RefreshTimer.Interval);
            Press(w, "Settings");
            Assert.True(Assert.Single(Buttons(w, "Forget token")).IsEffectivelyVisible);
            Press(w, "Home");
            Assert.Empty(Buttons(w, "Builds"));
            Assert.Empty(Buttons(w, "Switch project"));
            Assert.Equal(dock, SystemTop());
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task LeavingExpoSignInForUpdatesClearsTheInput()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = Launch(vault, dir);
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            Assert.Single(Find<TextBox>(w)).Text = Secret;
            Press(w, "Updates");
            Assert.Single(Buttons(w, "Save & check"));
            Press(w, "Tools");
            Press(w, "Open Expo");
            await Until(() => Has(w, "Use a personal token"));
            Assert.Empty(Assert.Single(Find<TextBox>(w)).Text ?? "");
            Assert.Equal(0, vault.Writes);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task SidebarGroupsEveryPageWithIconsTooltipsAndOneSelectedDestination()
    {
        var w = Open(_ => new("expo","mobile",[Item()]), navigateToBuilds:false);
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            Assert.True(Has(w,"EXPO") && Has(w,"INSIGHTS") && Has(w,"SYSTEM"));
            Assert.Equal("Connected to Expo",Connection(w));
            Assert.True(Has(w,AppPreferences.Version));
            for (var i=0;i<Pages.Length;i++)
            {
                var b = Assert.Single(Buttons(w,Pages[i]));
                var icon = Assert.Single(b.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>());
                Assert.NotNull(icon.Data);
                Assert.NotNull(ToolTip.GetTip(b));
                NavKey(w,(Key)((int)Key.D1+i));
                Assert.Equal(Pages[i],Assert.Single(Pages,name=>NavHelp(w,name)?.StartsWith("Current page")==true));
            }
            Assert.True(Has(w,"What’s new in 3.10"));
            Assert.True(Has(w,"BuildFinch now signs SHA256SUMS.txt for manual downloads."));
            Assert.True(Has(w,"Details + QR now shows build settings beside the QR code."));
            Assert.True(Has(w,"BuildFinch now builds all four desktop packages in parallel."));
            Assert.True(Has(w,"Routine automatic refreshes no longer fill your logs."));
            Press(w,"Back to settings");
            Assert.Equal("Current page",NavHelp(w,"Settings"));
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task ManualCollapseAndFavoriteStartupSurviveRestartWithoutChangingTheme()
    {
        var dir=Directory.CreateTempSubdirectory();
        var history=Path.Combine(dir.FullName,"downloads.json");
        var config=Path.Combine(dir.FullName,"settings.json");
        MainWindow Start() => Open(_=>new("expo","mobile",[Item()]),historyFile:history,navigateToBuilds:false);
        var w=Start();
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            Assert.Equal("Expanded",NavHelp(w,"Toggle sidebar"));
            Press(w,"Settings");
            Find<ComboBox>(w).Single(c=>c.Items.Contains("Dark")).SelectedItem="Dark";
            Find<ComboBox>(w).Single(c=>c.Items.Contains("Dashboard")).SelectedItem="Favorites";
            Press(w,"Toggle sidebar");
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
            Assert.True(new AppPreferences(config).Value.SidebarCollapsed);
            w.Quit();
            w=Start();
            await Until(()=>Has(w,"0 of 0 favorites") && Connection(w)=="Connected to Expo");
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
            Assert.Equal("Dark",new AppPreferences(config).Value.Theme);
            NavKey(w,Key.B);
            Assert.Equal("Expanded",NavHelp(w,"Toggle sidebar"));
            Assert.False(new AppPreferences(config).Value.SidebarCollapsed);
            Press(w,"Browse builds");
            Assert.True(Has(w,"1 of 1 loaded"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task NarrowWindowUsesTemporaryDrawerAndRestoresWidePreference()
    {
        var dir=Directory.CreateTempSubdirectory();
        var w=Open(_=>new("expo","mobile",[Item()]),historyFile:Path.Combine(dir.FullName,"history.json"));
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            w.Width=w.MinWidth;
            w.Height=w.MinHeight;
            await Until(()=>NavHelp(w,"Toggle sidebar")=="Collapsed");
            Press(w,"Toggle sidebar");
            Assert.Equal("Expanded",NavHelp(w,"Toggle sidebar"));
            NavKey(w,Key.Escape,false);
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
            NavKey(w,Key.B);
            Press(w,"About");
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
            Assert.True(Has(w,"Application"));
            Assert.False(File.Exists(Path.Combine(dir.FullName,"settings.json")));
            w.Width=1300;
            await Until(()=>NavHelp(w,"Toggle sidebar")=="Expanded");
            Press(w,"Toggle sidebar");
            w.Width=w.MinWidth;
            w.UpdateLayout();
            w.Width=1300;
            w.UpdateLayout();
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetentionChecksFileAgainAfterConfirmation(bool changed)
    {
        var folder = Directory.CreateTempSubdirectory();
        var target = Path.Combine(folder.FullName, "sample.apk");
        File.WriteAllText(target, "download");
        var hash = await BuildsClient.HashFile(target, CancellationToken.None);
        var record = new DownloadRecord("projects/test/builds", "test", "Android", "1", "2", "apk",
            target, DateTimeOffset.UtcNow.AddDays(-9), DownloadState.Completed, new(8, hash), null, Automatic: true);
        Assert.True(new LocalFile<DownloadLog>(folder.FullName, "downloads.json").Save(new(1, folder.FullName, [record])));
        Assert.True(new LocalFile<BuildAutomation>(folder.FullName, "build-automation.json")
            .Save(new(Days: 7, Folder: folder.FullName)));
        var w = Open(_ => new("expo", "mobile", [Item()]), historyFile: Path.Combine(folder.FullName, "downloads.json"));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Downloads");
            Press(w, "Automation");
            Press(w, "Remove file");
            Assert.True(File.Exists(target));
            if (changed) File.WriteAllText(target, "modified");
            Press(w, "Confirm removal");
            await Until(() => Has(w, changed ? "Skipped a missing" : "Removed the verified"));
            Assert.Equal(changed, File.Exists(target));
        }
        finally { w.Quit(); folder.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DownloadsExposeProjectAutomationAtSmallWindowSizes()
    {
        var w = Open(_ => new("expo", "mobile", [Item()]));
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Press(w, "Downloads");
            Assert.True(Has(w, "Automatic downloads · Off"));
            var viewport = Assert.Single(Find<ScrollViewer>(w), v => v.Name == "WorkspaceViewport");
            foreach (var (width, height) in new[] { (910, 450), (1040, 540), (1280, 720), (1920, 1080) })
            {
                w.Width = width;
                w.Height = height;
                await Until(() => w.Bounds.Width == width && w.Bounds.Height == height);
                w.UpdateLayout();
                Assert.Equal(width < 1040, viewport.Extent.Width > viewport.Viewport.Width);
                Assert.Equal(height < 540, viewport.Extent.Height > viewport.Viewport.Height);
            }
            Press(w, "Automation");
            Assert.Contains(Find<ComboBox>(w), c => AutomationProperties.GetName(c) == "Automatic download platform");
            Press(w, "Save automation");
            Assert.True(Has(w, "Saved for the current project."));
            Press(w, "Close");
        }
        finally { w.Quit(); }
    }

    [AvaloniaFact]
    public async Task AutomaticDownloadsSkipStartupAndNeverOverwrite()
    {
        var folder = Directory.CreateTempSubdirectory();
        var history = Path.Combine(folder.FullName, "downloads.json");
        var file = new LocalFile<BuildAutomation>(folder.FullName, "build-automation.json");
        Assert.True(file.Save(new(true, Folder: folder.FullName)));
        var log = new LocalFile<DownloadLog>(folder.FullName, "downloads.json");
        Assert.True(log.Save(new(1, folder.FullName, [])));
        var first = Item("first");
        var second = Item("second") with { CreatedAt = first.CreatedAt };
        var third = Item("third") with { CreatedAt = first.CreatedAt.AddDays(2) };
        Build[] page = [first];
        var target = Path.Combine(folder.FullName, second.FileName);
        var existing = Path.Combine(folder.FullName, third.FileName);
        File.WriteAllText(existing, "original");
        var w = Open(_ => new("expo", "mobile", page), historyFile: history,
            file: () => new(HttpStatusCode.OK) { Content = new ByteArrayContent([80, 75, 3, 4]) });
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            page = [third, second, first];
            await w.AutoRefresh();
            await Until(() => File.Exists(target) && log.Read()?.History.Count > 0);
            await w.AutoRefresh();
            Assert.True(Assert.Single(log.Read()!.History).Automatic);
            Assert.False(File.Exists(Path.Combine(folder.FullName, first.FileName)));
            Assert.Equal("original", File.ReadAllText(existing));
        }
        finally { w.Quit(); folder.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FavoritesFetchesOlderBuildsWithoutChangingBuildFiltersAndSupportsActions()
    {
        var dir=Directory.CreateTempSubdirectory();
        var store=new Favorites(dir.FullName);
        var older=Item(OtherBuild) with { Platform="IOS", BuildProfile="preview", AppBuildVersion="177" };
        store.Set("projects/test/builds",older.Id,true);
        var w=Open(_=>new("expo","mobile",[Item("latest")]),saved:older,store:store);
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            Press(w,"Add favorite");
            Assert.Single(Find<TextBox>(w)).Text="hidden";
            await Until(()=>Has(w,"0 of 1 loaded"));
            Press(w,"Favorites");
            await Until(()=>Has(w,"2 of 2 favorites"));
            Assert.Equal(2,Buttons(w,"Download").Length);
            AnalyticsFilter(w,"Favorites platform").SelectedItem="iOS";
            Assert.True(Has(w,"1 of 2 favorites"));
            Assert.True(Has(w,"177"));
            Press(w,"Details + QR");
            Assert.Contains(Find<SelectableTextBlock>(w),t=>t.Text==older.Id);
            Press(w,"Close");
            Assert.Single(Buttons(w,"Copy link"));
            AnalyticsFilter(w,"Favorites environment").SelectedItem="Production";
            Assert.True(Has(w,"No matching favorites"));
            Press(w,"Clear filters");
            NavKey(w,Key.F);
            var query=Assert.Single(Find<TextBox>(w));
            Assert.True(query.IsFocused);
            query.Text="177";
            await Until(()=>Has(w,"1 of 2 favorites"));
            Press(w,"Remove favorite");
            Assert.DoesNotContain(older.Id, store.Read("projects/test/builds"));
            Press(w,"Builds");
            Assert.Equal("hidden",Assert.Single(Find<TextBox>(w)).Text);
            Assert.True(Has(w,"0 of 1 loaded"));
            Press(w,"Favorites");
            Assert.Equal("177",Assert.Single(Find<TextBox>(w)).Text);
        }
        finally {w.Quit(); dir.Delete(true);}
    }

    [AvaloniaFact]
    public async Task UnavailableOlderFavoriteDoesNotBlockTheRemainingBuildsOrOfflineBrowsing()
    {
        var dir=Directory.CreateTempSubdirectory();
        var store=new Favorites(dir.FullName);
        store.Set("projects/test/builds",BuildId,true);
        store.Set("projects/test/builds",OtherBuild,true);
        int lookups=0;
        bool offline=false;
        var w=Open(_ => offline ? throw new HttpRequestException() : new("expo","mobile",[Item(BuildId)]),
            store:store, favorite:id =>
            {
                Assert.Equal(OtherBuild, id);
                if (++lookups == 1) return null; // Expo returns null for a missing build on refresh.
                throw new InvalidDataException();
            });
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            Press(w,"Favorites");
            await Until(()=>Has(w,"Could not load older favorites"));
            Assert.Equal(2, lookups);
            Assert.True(Has(w,"1 of 2 favorites"));
            Assert.True(Assert.Single(Buttons(w,"Refresh")).IsEnabled);
            Assert.True(Assert.Single(Buttons(w,"Download")).IsEnabled);
            offline=true;
            await w.AutoRefresh();
            Assert.Equal("Offline",Connection(w));
            Assert.False(Assert.Single(Buttons(w,"Download")).IsEnabled);
            Press(w,"Remove favorite");
            Assert.True(Has(w,"No favorites in the offline catalog"));
            Assert.Contains(OtherBuild,store.Read("projects/test/builds"));
        }
        finally { w.Quit();dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(540)]
    [InlineData(400)]
    public async Task ShortSidebarLeavesRoomForEveryIconAndItsBadge(int height)
    {
        var updated=false;
        var w=Open(_=>new("expo","mobile",updated ? [Item("extra"),Item()] : [Item()]));
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            updated=true;
            await w.AutoRefresh();
            w.Width=w.MinWidth;
            w.Height=height;
            await Until(()=>NavHelp(w,"Toggle sidebar")=="Collapsed");
            using var frame=w.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var footer=Assert.Single(Find<TextBlock>(w),t=>AutomationProperties.GetName(t)=="Connection status");
            Assert.False(footer.IsEffectivelyVisible);
            var workspace = Assert.Single(Find<ScrollViewer>(w), v => v.Name == "WorkspaceViewport");
            Assert.Equal(height, w.Bounds.Height);
            var bottom=0d;
            foreach (var name in new[]{"Dashboard","Builds","Downloads","Favorites","Analytics","Costs","Notifications","Updates","Settings","About"})
            {
                var button=Assert.Single(Buttons(w,name));
                var y=button.TranslatePoint(new Point(0,0),workspace)!.Value.Y;
                Assert.True(y>=bottom);
                bottom=y+button.Bounds.Height;
                Assert.InRange(bottom,1,workspace.Extent.Height-25);
            }
            if (height < 540)
            {
                workspace.ScrollToEnd();
                using var end = w.CaptureRenderedFrame();
                var about = Assert.Single(Buttons(w, "About"));
                Assert.InRange(about.TranslatePoint(new Point(0, about.Bounds.Height), w)!.Value.Y, 1, w.Bounds.Height);
                workspace.ScrollToHome();
            }
            var costs = Assert.Single(Buttons(w, "Costs"));
            var viewport = costs.GetLogicalAncestors().OfType<ScrollViewer>().First();
            Assert.True(viewport.Extent.Height <= viewport.Viewport.Height + 1,
                $"Expo menu {viewport.Extent.Height} exceeds {viewport.Viewport.Height}");
            Press(w, "Toggle sidebar");
            using var expanded = w.CaptureRenderedFrame();
            Assert.True(footer.IsEffectivelyVisible);
            Assert.True(viewport.Extent.Height <= viewport.Viewport.Height + 1,
                $"Expanded Expo menu {viewport.Extent.Height} exceeds {viewport.Viewport.Height}");
            var badge=Assert.Single(Find<TextBlock>(w),t=>AutomationProperties.GetName(t)=="Notifications count");
            Assert.True(badge.IsEffectivelyVisible);
            Assert.Equal("1",badge.Text);
            Press(w,"Notifications");
            Assert.False(badge.IsEffectivelyVisible);
        }
        finally {w.Quit();}
    }

    [AvaloniaFact]
    public async Task CommandPaletteSearchArrowKeysEnterEscapeAndNoResults()
    {
        var calls=0;
        var w=Open(_=>{calls++;return new("expo","mobile",[Item()]);});
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            NavKey(w,Key.K);
            var input=CommandInput(w);
            Assert.True(input.IsFocused);
            Assert.Empty(Buttons(w,"Run Compare builds"));
            NavKey(w,Key.Up,false);
            Assert.Equal("Startup & offline",AutomationProperties.GetHelpText(input));
            NavKey(w,Key.Down,false);
            Assert.Equal("Tools",AutomationProperties.GetHelpText(input));
            input.Text="nonexistent";
            await Until(()=>Has(w,"No matching commands"));
            NavKey(w,Key.Enter,false);
            Assert.True(input.IsFocused);
            input.Text="INSIGHTS   bud";
            await Until(()=>Buttons(w,"Run Costs & budgets").Length==1);
            NavKey(w,Key.Enter,false);
            Assert.Equal("Current page",NavHelp(w,"Costs"));
            NavKey(w,Key.K);
            NavKey(w,Key.D2);
            Assert.Equal("Current page",NavHelp(w,"Costs"));
            NavKey(w,Key.Escape,false);
            Assert.Empty(Buttons(w,"Run Dashboard"));
            Press(w,"Command palette");
            Press(w,"Run Refresh builds");
            await Until(()=>calls==2);
            Press(w,"Command palette");
            Press(w,"Run Toggle sidebar");
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
            Press(w,"Command palette");
            Press(w,"Run Favorites");
            Assert.True(Has(w,"Star a build"));
        }
        finally {w.Quit();}
    }

    [AvaloniaFact]
    public async Task CommandsOpenSearchFilterComparisonAndStartupDialogs()
    {
        var w=Open(_=>new("expo","mobile",[Item("a"),Item("b")]),navigateToBuilds:false);
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            void Run(string name) { NavKey(w,Key.K); Press(w,"Run "+name); }
            Run("Search builds");
            Assert.True(Assert.Single(Find<TextBox>(w)).IsFocused);
            Run("Saved filters");
            Assert.Single(Buttons(w,"Save current"));
            Press(w,"Close");
            Run("Compare builds");
            Assert.Single(Buttons(w,"Close"));
            Press(w,"Close");
            Run("Startup & offline");
            Assert.NotNull(Check(w,"Launch BuildFinch at login"));
            NavKey(w,Key.Escape,false);
            Assert.Empty(Buttons(w,"Close"));
        }
        finally {w.Quit();}
    }

    [AvaloniaFact]
    public async Task ProjectPickerWorksInCompactModeAndResetsFavoriteSearch()
    {
        var dir=Directory.CreateTempSubdirectory();
        var w=ProjectWindow(dir,new Vault{Value=Secret});
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            Press(w,"Builds");
            Press(w,"Add favorite");
            Press(w,"Toggle sidebar");
            Press(w,"Favorites");
            Assert.True(Has(w,"1 of 1 favorites"));
            Assert.Single(Find<TextBox>(w)).Text="old search";
            NavKey(w,Key.K);
            Press(w,"Run Switch project");
            await Until(()=>Has(w,"Expo projects"));
            Press(w,"Close");
            await PickProject(w,OtherProject);
            await Until(()=>ActiveProjectIs(w,"@field-team/field-app"));
            Press(w,"Favorites");
            Assert.True(Has(w,"0 of 0 favorites"));
            Assert.True(string.IsNullOrEmpty(Assert.Single(Find<TextBox>(w)).Text));
            Assert.Equal("Collapsed",NavHelp(w,"Toggle sidebar"));
        }
        finally {w.Quit();dir.Delete(true);}
    }

    [AvaloniaFact]
    public async Task StatusTransitionsThroughOfflineAndReconnectingWhileOnAnotherPage()
    {
        var dir=Directory.CreateTempSubdirectory();
        bool fail = false;
        TaskCompletionSource? hold = null;
        using var api = new FixtureClient(load: async ct =>
        {
            if (fail) throw new HttpRequestException();
            if (hold != null) await hold.Task.WaitAsync(ct);
            return new Page("expo", "mobile", [Item()]);
        });
        var w=new MainWindow(api,store:new Favorites(dir.FullName), historyFile:Path.Combine(dir.FullName,"history.json"),
            settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")));
        try
        {
            w.Show();
            await Until(()=>Connection(w)=="Connected to Expo");
            Press(w,"About");
            fail=true;
            await w.AutoRefresh();
            Assert.Equal("Offline",Connection(w));
            fail=false;
            hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var retry=w.AutoRefresh();
            Assert.Equal("Reconnecting…",Connection(w));
            hold.SetResult();
            await retry;
            Assert.Equal("Connected to Expo",Connection(w));
            Assert.Equal("Current page",NavHelp(w,"About"));
        }
        finally{w.Quit();dir.Delete(true);}
    }
}
