using System.Net;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using static QuantumOps.Tests.CostTests;

namespace QuantumOps.Tests;

public partial class WindowTests
{
    sealed class CostServer
    {
        public bool Deny, Invalid, Missing, Offline, Partial, ExtraPage, BadOwner, Admin, BadCycle;
        public int CostCalls, HistoryCalls, PaymentCalls;
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public CostBuild[]? Sample;

        public HttpResponseMessage Respond(HttpRequestMessage req)
        {
            var vars = Variables(req);
            using var json = JsonDocument.Parse(req.Content!.ReadAsStringAsync().Result);
            var query = json.RootElement.GetProperty("query").GetString()!;
            if (Offline) throw new HttpRequestException();
            var month = new DateTimeOffset(Now.Year, Now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var id = BadOwner ? "other" : "org";
            var cycle = new { start = month, end = BadCycle ? month : month.AddMonths(1) };
            var when = month.AddTicks((Now - month).Ticks / 2);
            string[] effective = Deny ? [] : Admin ? ["VIEW","ADMIN"] : ["VIEW"];
            if (query.Contains("query PaymentHistory"))
            {
                PaymentCalls++;
                Assert.DoesNotContain("receiptUrl",query);
                var charges = new[] { new { id = "paid", paid = true, wasRefunded = false, createdAt = Now },
                    new { id = "paid", paid = true, wasRefunded = false, createdAt = Now },
                    new { id = "refund", paid = true, wasRefunded = true, createdAt = Now.AddDays(-1) },
                    new { id = "new", paid = false, wasRefunded = false, createdAt = Now.AddDays(-2) } };
                return Data(new { data = new { account = new { byId = new { id,
                    viewerUserPermission2 = new { effectivePermissions = effective }, billing = new { charges } } } } });
            }
            if (query.Contains("query CostAccess"))
            {
                CostCalls++;
                return Data(new { data = new { app = new { byId = new { id = CostTests.Project, slug = "sample-mobile",
                    ownerAccount = new { id = "org", name = "team", billingPeriod = cycle,
                    viewerUserPermission2 = new { effectivePermissions = effective } } } } } });
            }
            if (query.Contains("query BuildUsage"))
            {
                if (Invalid) return Data(new { errors = new[] { new { message = Secret } } });
                var d = vars.GetProperty("date").GetDateTimeOffset();
                var start = new DateTimeOffset(d.Year,d.Month,1,0,0,0,TimeSpan.Zero);
                return Data(new { data = new { account = new { byId = new { id,
                    billingPeriodUsage = Missing ? null : Rates(start) } } } });
            }
            if (query.Contains("query BuildOverage"))
                return Data(new { data = new { account = new { byId = new { id, usageMetrics = new { byBillingPeriod =
                    new { totalCost = 125, billingPeriod = cycle, unavailableServiceUsageMetrics =
                        Missing ? new object[] { new { service = "BUILDS" } } : Array.Empty<object>() } } } } } });
            if (query.Contains("query CostHistory"))
            {
                HistoryCalls++;
                var rows = Sample ?? [Row(1, at:when), Row(2,"ERRORED",true,when,true),
                    Row(3, at:month.AddMonths(-1))];
                var node = new { id = CostTests.Project, slug = "sample-mobile", builds = rows };
                var other = new { id = Second, slug = "field-app", builds = new[] { Row(4,at:when,profile:"preview") } };
                var next = vars.GetProperty("after").ValueKind == JsonValueKind.String;
                var edges = ExtraPage ? (next ? new[] { new { node = other } } : new[] { new { node } }) :
                    new[] { new { node }, new { node = other } };
                return Data(new { data = new { account = new { byId = new { id, appsPaginated = new { edges,
                    pageInfo = new { hasNextPage = Partial || ExtraPage && !next, endCursor = ExtraPage ? "more" : null } } } } } });
            }
            if (query.Contains("query MoreCosts"))
                return Data(new { data = new { app = new { byId = new { id = CostTests.Project, slug = "sample-mobile",
                    ownerAccount = new { id }, builds = new[] { Row(999, at:when) } } } } });
            if (vars.TryGetProperty("appId", out var appId) && appId.GetString() == TestProject.Id)
                return Data(new { data = new { app = new { byId = new { id = TestProject.Id,
                    slug = "sample-mobile", ownerAccount = new { id = "org", name = "team",
                        viewerUserPermission2 = new { effectivePermissions = effective } }, builds = new[] { ExpoRow() } } } } });
            return TwoProjects(req);
        }
    }

    [Fact]
    public async Task ExpoUsageRequiresAccessAndRejectsOtherAccountsAndUnavailableData()
    {
        var server = new CostServer { Deny = true };
        using var c = Direct(server.Respond);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            c.ReadCosts(TestProject.Key, server.Now, TestContext.Current.CancellationToken));
        await c.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        Task<CostReport> Read() => c.ReadCosts(TestProject.Key, server.Now, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(Read);
        Assert.Equal(0,server.HistoryCalls);
        server.Deny = false;
        server.BadCycle = true;
        await Assert.ThrowsAsync<InvalidDataException>(Read);
        server.BadCycle = false;
        server.BadOwner = true;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(Read);
        server.BadOwner = false;
        server.Missing = true;
        await Assert.ThrowsAsync<InvalidDataException>(Read);
        server.Missing = false;
        server.Invalid = true;
        var partial = await Read();
        Assert.Null(partial.Current);
        Assert.Null(partial.Summary(CostTests.Project).Total);
        Assert.Equal(1.25m, partial.Overage);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            c.ReadCosts(TestProject.Key,server.Now,new CancellationToken(true)));
    }

    [Fact]
    public async Task PaymentDetailsRequireFreshPermissionAndDoNotDoubleCountRefunds()
    {
        var token = TestContext.Current.CancellationToken;
        var server = new CostServer();
        using var c = Direct(server.Respond);
        await c.Connect(Secret, token, TestProject.Id);
        var viewer = await c.ReadCosts(TestProject.Key, server.Now, token);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => c.Payments(viewer, token));
        Assert.Equal(0,server.PaymentCalls);
        server.Admin = true;
        var owner = await c.ReadCosts(TestProject.Key, server.Now, token);
        Assert.Equal(0,server.PaymentCalls);
        Assert.Equal(["Paid","Refunded","Unpaid"],(await c.Payments(owner, token)).Select(p => p.Status));
        server.Admin = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => c.Payments(owner, token));
        Assert.Equal(viewer.Summary(null).Total,owner.Summary(null).Total);
    }

    [AvaloniaFact]
    public async Task UsageDetailsShowWorkerRatesAndDropPaymentsWhenAccessChanges()
    {
        var dir = Directory.CreateTempSubdirectory();
        new ProjectStorage(dir.FullName).Remember(new(TestProject.Id, "sample-mobile", "team"));
        var server = new CostServer { Admin = true };
        var w = ProjectWindow(dir,new Vault{Value=Secret},server.Respond);
        try
        {
            await Until(()=>Has(w,"Latest available builds"));
            Press(w,"Costs");
            await Until(()=>Has(w,"2 of 2 priced"));
            Press(w,"Usage details");
            Assert.True(Has(w,"ANDROID MEDIUM"));
            Assert.True(Has(w,"IOS LARGE"));
            Assert.True(Has(w,"Credit allowance $100.00"));
            Press(w,"Load payments");
            await Until(()=>Has(w,"Refunded"));
            server.Admin = false;
            await w.AutoRefresh();
            await Until(()=>!Has(w,"Refunded"));
            await Until(()=>Buttons(w,"Usage details").Length == 1);
            Press(w,"Usage details");
            Assert.True(Has(w,"owner or admin"));
            Assert.Empty(Buttons(w,"Load payments"));
            Press(w,"Close");
            Assert.Equal(1,server.PaymentCalls);
        }
        finally {w.Quit();dir.Delete(true);}
    }

    [Fact]
    public async Task ExpoHistoryPaginatesProjectsAndBuildsAndMarksTruncation()
    {
        var token = TestContext.Current.CancellationToken;
        var server = new CostServer { ExtraPage = true };
        server.Sample = Enumerable.Range(100,50).Select(i => Row(i,at:server.Now)).ToArray();
        using var c = Direct(server.Respond);
        await c.Connect(Secret, token, TestProject.Id);
        var report = await c.ReadCosts(TestProject.Key, server.Now, token);
        Assert.True(report.AllProjects);
        Assert.Equal(2, server.HistoryCalls);
        Assert.Equal(51m, report.Summary(CostTests.Project).Total);
        Assert.Equal(52m, report.Summary(null).Total);
        server.ExtraPage = false;
        server.Partial = true;
        Assert.False((await c.ReadCosts(TestProject.Key, server.Now, token)).AllProjects);
    }

    static TextBox BudgetInput(Window w, string name) => Find<TextBox>(w).Single(t => AutomationProperties.GetName(t) == name);

    [AvaloniaFact]
    public async Task CostPageScopesGroupsExportsAndOpensExactBuild()
    {
        var dir = Directory.CreateTempSubdirectory();
        new ProjectStorage(dir.FullName).Remember(new(TestProject.Id, "sample-mobile", "team"));
        var csv = Path.Combine(dir.FullName, "report.csv");
        Uri? opened = null;
        var server = new CostServer();
        var w = new MainWindow(Direct(server.Respond), vault:new Vault { Value=Secret }, picker: _ => Task.FromResult<string?>(csv),
            store:new Favorites(dir.FullName), historyFile: Path.Combine(dir.FullName,"history.json"),
            settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")),
            browser: u => { opened = u; return Task.FromResult(true); });
        try
        {
            w.Show();
            Press(w, "Open Expo");
            await Until(()=>Has(w,"Latest available builds"));
            Assert.Equal(0,server.CostCalls);
            var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            w.KeyPress(Key.D7,mod,PhysicalKey.None,null);
            w.KeyRelease(Key.D7,mod,PhysicalKey.None,null);
            await Until(()=>Has(w,"2 of 2 priced"));
            Assert.True(Has(w,"$5.00"));
            Assert.True(Has(w,"$55.00"));
            Assert.True(Has(w,"$1.25"));
            Press(w,"Open in Expo");
            Assert.EndsWith("/sample-mobile/builds/" + Row(2).Id,opened!.AbsoluteUri);
            Press(w,"Export CSV");
            await Until(()=>Has(w,"exported to CSV"));
            var text = File.ReadAllText(csv);
            Assert.DoesNotContain(Secret,text);
            Assert.DoesNotContain("field-app",text);
            Assert.DoesNotContain("signature",text);
            AnalyticsFilter(w,"Cost scope").SelectedIndex = 1;
            Assert.True(Has(w,"$6.00"));
            Assert.True(Has(w,"field-app"));
            AnalyticsFilter(w,"Cost breakdown").SelectedIndex = 2;
            Assert.True(Has(w,"Android"));
            AnalyticsFilter(w,"Cost breakdown").SelectedIndex = 3;
            Assert.True(Has(w,"M4 Pro Large"));
            server.Deny = true;
            await w.AutoRefresh();
            await Until(()=>Has(w,"denied usage access"));
            Assert.False(Has(w,"$6.00"));
            Assert.False(Buttons(w,"Export CSV").Single().IsEnabled);
            server.Deny = false;
            server.Offline = true;
            await w.AutoRefresh();
            Assert.True(Has(w,"Budget checks are paused"));
            server.Offline = false;
            Press(w,"Refresh");
            await Until(()=>Has(w,"3 of 3 priced"));
            await PickProject(w,Second);
            await Until(()=>ActiveProjectIs(w, "@field-team/field-app"));
            Assert.False(Has(w,"$6.00"));
        }
        finally {w.Quit(); dir.Delete(true);}
    }

    [AvaloniaFact]
    public async Task PartialCoverageExpandsRowsAndHandlesReceiptBrowserAndFileFailures()
    {
        var dir = Directory.CreateTempSubdirectory();
        new ProjectStorage(dir.FullName).Remember(new(TestProject.Id, "sample-mobile", "team"));
        var server = new CostServer { Admin = true, Invalid = true };
        server.Sample = Enumerable.Range(1,12).Select(i => Row(i, "ERRORED", at:server.Now, profile:"group-"+i)).ToArray();
        var w = new MainWindow(Direct(server.Respond), vault:new Vault {Value=Secret},
            picker:_=>Task.FromResult<string?>(dir.FullName), browser:_=>Task.FromResult(false),
            historyFile:Path.Combine(dir.FullName,"history.json"), store:new Favorites(dir.FullName),
            settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")));
        try
        {
            w.Show();
            Press(w, "Open Expo");
            await Until(()=>Has(w,"Latest available builds"));
            Press(w,"Costs");
            await Until(()=>Has(w,"Partial coverage"));
            Assert.Equal(8,Buttons(w,"Open in Expo").Length);
            Press(w,"Show more groups");
            Press(w,"Show more builds");
            Assert.Empty(Buttons(w,"Show more groups"));
            Assert.Equal(12,Buttons(w,"Open in Expo").Length);
            Click(Buttons(w,"Open in Expo").First());
            Assert.True(Has(w,"Could not open Expo"));
            Press(w,"Export CSV");
            await Until(()=>Has(w,"Could not export CSV"));
            AnalyticsFilter(w,"Cost breakdown").SelectedIndex = 0;
            AnalyticsFilter(w,"Cost scope").SelectedIndex = 1;
            Assert.True(Has(w,"Account budget"));
            Press(w,"Usage details");
            Assert.True(Has(w,"did not return worker rates"));
            Press(w,"Expo receipts");
            Assert.True(Has(w,"Could not open Expo receipts"));
            server.Admin = false;
            Press(w,"Load payments");
            await Until(()=>Has(w,"Payments unavailable"));
            Assert.False(Has(w,"Refunded"));
            Press(w,"Close");
        }
        finally {w.Quit();dir.Delete(true);}
    }

    [AvaloniaFact]
    public async Task ActiveBudgetRunsFromDashboardAndDoesNotRepeatAfterRestart()
    {
        var dir = Directory.CreateTempSubdirectory();
        new ProjectStorage(dir.FullName).Remember(new(TestProject.Id, "sample-mobile", "team"));
        var server = new CostServer { Sample = [Row(1,at:DateTimeOffset.UtcNow.AddSeconds(-1))] };
        var alerts = new List<ActivityItem>();
        MainWindow Start()
        {
            var window = new MainWindow(Direct(server.Respond), vault:new Vault {Value=Secret}, popup:alerts.Add,
                historyFile:Path.Combine(dir.FullName,"history.json"), store:new Favorites(dir.FullName),
                settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")));
            window.Show();
            Press(window, "Open Expo");
            return window;
        }
        var book = new BudgetBook(dir.FullName);
        Assert.True(book.Set("org",CostTests.Project,new("org","team",CostTests.Project,100,[80,100])));
        var w = Start();
        try
        {
            await Until(()=>server.HistoryCalls == 1);
            Assert.Empty(alerts);
            server.Sample = Enumerable.Range(100,26).Select(i=>Row(i,ios:true,at:server.Now)).ToArray();
            await w.AutoRefresh();
            await Until(()=>alerts.Count > 0);
            Assert.Equal("Monthly budget alerts",Assert.Single(alerts).Title);
            Assert.True(Has(w,"Latest available builds"));
            w.Quit();
            w = Start();
            await Until(()=>server.HistoryCalls >= 3);
            Press(w,"Notifications");
            await Until(()=>Has(w,"Budget threshold reached"));
            Assert.Equal(2,Find<TextBlock>(w).Count(t=>t.Text=="Budget threshold reached"));
            Assert.Single(alerts);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task BudgetEditorValidatesNotifiesInBackgroundAndRemovesRule()
    {
        var dir = Directory.CreateTempSubdirectory();
        new ProjectStorage(dir.FullName).Remember(new(TestProject.Id, "sample-mobile", "team"));
        var server = new CostServer();
        var alerts = new List<ActivityItem>();
        var w = new MainWindow(Direct(server.Respond), vault:new Vault {Value=Secret}, popup:alerts.Add,
            historyFile:Path.Combine(dir.FullName,"history.json"), store:new Favorites(dir.FullName),
            settings:new AlertPreferences(Path.Combine(dir.FullName,"alerts.json")));
        try
        {
            w.Show();
            Press(w, "Open Expo");
            await Until(()=>Has(w,"Latest available builds"));
            Press(w,"Costs");
            await Until(()=>Has(w,"Project budget"));
            Press(w,"Set budget");
            var levels = BudgetInput(w,"Alert thresholds");
            Assert.Equal("80, 100",levels.Text);
            levels.Text = "100";
            Press(w,"Save budget");
            Assert.True(Has(w,"positive USD limit"));
            BudgetInput(w,"Monthly limit in USD").Text = "10000";
            Press(w,"Save budget");
            Assert.Empty(alerts);
            Assert.True(Has(w,"$10,000.00"));
            Press(w,"Dashboard");
            server.Sample = Enumerable.Range(1,10).Select(i=>Row(i,at:server.Now)).ToArray();
            await w.AutoRefresh();
            await Until(()=>server.CostCalls >= 2);
            Press(w,"Costs");
            await Until(()=>Has(w,"10 of 10 priced"));
            Press(w,"Set budget");
            BudgetInput(w,"Monthly limit in USD").Text = "10";
            Press(w,"Save budget");
            Assert.Equal("Budget threshold reached",Assert.Single(alerts).Title);
            Press(w,"Notifications");
            Assert.True(Has(w,"Budget threshold reached"));
            await w.AutoRefresh();
            await Until(()=>server.CostCalls >= 4);
            Assert.Single(alerts);
            Press(w,"Costs");
            await Until(()=>Has(w,"Project budget"));
            Press(w,"Set budget");
            Press(w,"Remove budget");
            Assert.True(Has(w,"No limit set"));
            Assert.Null(new BudgetBook(dir.FullName).Find("org",CostTests.Project));
        }
        finally {w.Quit(); dir.Delete(true);}
    }
}
