using System.Net;
using System.Net.Http.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    static void NavKey(Window w, Key key, bool modifier = true)
    {
        var mod = !modifier ? RawInputModifiers.None : OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        w.KeyPress(key, mod, PhysicalKey.None, null);
        w.KeyRelease(key, mod, PhysicalKey.None, null);
    }

    static string? NavHelp(Window w, string control) => AutomationProperties.GetHelpText(Assert.Single(Buttons(w, control)));
    static TextBox CommandInput(Window w) => Find<TextBox>(w).Single(t => AutomationProperties.GetName(t) == "Command search");
    static string? Connection(Window w) => Find<TextBlock>(w).Single(t => AutomationProperties.GetName(t) == "Connection status").Text;
    static string[] Pages => ["Dashboard", "Builds", "Downloads", "Notifications", "Settings", "Analytics", "Costs", "Favorites", "About"];

    [AvaloniaFact]
    public async Task SidebarGroupsEveryPageWithIconsTooltipsAndOneSelectedDestination()
    {
        var w = Open(_ => new("expo","mobile",[Item()]), navigateToBuilds:false);
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            Assert.True(Has(w,"WORKSPACE") && Has(w,"INSIGHTS") && Has(w,"SYSTEM"));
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
            Assert.True(Has(w,"What’s new in 3.3"));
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
        var w=Open(url=>
        {
            if (offline) throw new HttpRequestException();
            if (url.EndsWith(OtherBuild))
            {
                if (++lookups==1) throw new HttpRequestException();
                throw new InvalidDataException();
            }
            return new("expo","mobile",[Item(BuildId)]);
        },store:store);
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            Press(w,"Favorites");
            await Until(()=>Has(w,"Could not load older favorites"));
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

    [AvaloniaFact]
    public async Task ShortSidebarLeavesRoomForEveryIconAndItsBadge()
    {
        var updated=false;
        var w=Open(_=>new("expo","mobile",updated ? [Item("extra"),Item()] : [Item()]));
        try
        {
            await Until(()=>Has(w,"1 of 1 loaded"));
            updated=true;
            await w.AutoRefresh();
            w.Width=w.MinWidth;
            w.Height=w.MinHeight;
            await Until(()=>NavHelp(w,"Toggle sidebar")=="Collapsed");
            using var frame=w.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var footer=Assert.Single(Find<TextBlock>(w),t=>AutomationProperties.GetName(t)=="Connection status");
            Assert.False(footer.IsEffectivelyVisible);
            var bottom=0d;
            foreach (var name in new[]{"Dashboard","Builds","Downloads","Favorites","Analytics","Costs","Notifications","Settings","About"})
            {
                var button=Assert.Single(Buttons(w,name));
                var y=button.TranslatePoint(new Point(0,0),w)!.Value.Y;
                Assert.True(y>=bottom);
                bottom=y+button.Bounds.Height;
                Assert.InRange(bottom,1,w.Bounds.Height-25);
            }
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
            Assert.Equal("Dashboard",AutomationProperties.GetHelpText(input));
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
            Assert.NotNull(Check(w,"Launch QuantumOps at login"));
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

    sealed class ReconnectHandler : HttpMessageHandler
    {
        public bool Fail;
        public TaskCompletionSource? Hold;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if (Fail) throw new HttpRequestException();
            if (Hold != null) await Hold.Task.WaitAsync(ct);
            object data=req.RequestUri!.AbsolutePath=="/projects" ? new Catalog([new("test")]) :
                new Page("expo","mobile",[Item()]);
            return new(HttpStatusCode.OK){Content=JsonContent.Create(data)};
        }
    }

    [AvaloniaFact]
    public async Task StatusTransitionsThroughOfflineAndReconnectingWhileOnAnotherPage()
    {
        var dir=Directory.CreateTempSubdirectory();
        var handler=new ReconnectHandler();
        using var api=new GatewayClient(new HttpClient(handler){BaseAddress=new Uri("http://test/")});
        var w=new MainWindow(api,store:new Favorites(dir.FullName), historyFile:Path.Combine(dir.FullName,"history.json"),
            settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")));
        try
        {
            w.Show();
            await Until(()=>Connection(w)=="Connected to Expo");
            Press(w,"About");
            handler.Fail=true;
            await w.AutoRefresh();
            Assert.Equal("Offline",Connection(w));
            handler.Fail=false;
            handler.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var retry=w.AutoRefresh();
            Assert.Equal("Reconnecting…",Connection(w));
            handler.Hold.SetResult();
            await retry;
            Assert.Equal("Connected to Expo",Connection(w));
            Assert.Equal("Current page",NavHelp(w,"About"));
        }
        finally{w.Quit();dir.Delete(true);}
    }
}
