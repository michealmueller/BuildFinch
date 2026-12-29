using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    [Theory]
    [InlineData("VIEW,RUN,PUBLISH,ADMIN,OWN", "Owner", true, true)]
    [InlineData("ADMIN", "Admin", true, true)]
    [InlineData("VIEW,PUBLISH,PUBLISH_PROTECTED", "Release Manager", true, false)]
    [InlineData("PUBLISH,VIEW", "Developer", true, false)]
    [InlineData("RUN,VIEW", "Runner", true, false)]
    [InlineData("VIEW", "Viewer", true, false)]
    [InlineData("RUN", "Runner", false, false)]
    [InlineData("", "No account access", false, false)]
    [InlineData("UNRECOGNIZED", "Unknown", false, false)]
    public void EffectiveRoleUsesOnlyRecognizedGrants(string flags, string role, bool usage, bool payments)
    {
        var access = AccountAccess.From("org", flags.Split(',', StringSplitOptions.RemoveEmptyEntries))!;
        Assert.Equal(role, access.Role);
        Assert.Equal(usage, access.CanReadUsage);
        Assert.Equal(payments, access.CanReadPayments);
        Assert.Null(AccountAccess.From(null, ["ADMIN"]));
        Assert.Null(AccountAccess.From("org", null));
    }

    static string QueryText(HttpRequestMessage request)
    {
        using var json = JsonDocument.Parse(request.Content!.ReadAsStringAsync().Result);
        return json.RootElement.GetProperty("query").GetString()!;
    }

    static HttpResponseMessage GrantPage(params string[] grants) => Data(new { data = new { app = new { byId = new {
        id = TestProject.Id, slug = "sample-mobile", ownerAccount = new { id = "org", name = "team",
            viewerUserPermission2 = new { permissions = new[] { "OWN" }, effectivePermissions = grants } },
        builds = new[] { ExpoRow() }
    } } } });

    static HttpResponseMessage GraphDenied(string code = "FORBIDDEN") => Data(new {
        errors = new[] { new { message = Secret, extensions = new { code } } }
    });

    [AvaloniaTheory]
    [InlineData("VIEW")]
    [InlineData("PUBLISH")]
    public async Task DashboardOmitsDeferredControls(string permission)
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = ProjectWindow(dir, new Vault { Value = Secret }, request =>
            QueryText(request).Contains("meActor") ? TwoProjects(request) : GrantPage(permission));
        try
        {
            await Until(() => Has(w, "Production   ·   APK"));
            Assert.Empty(Buttons(w, "Start build"));
            Assert.False(Has(w, "Build Command Center"));
            Assert.Empty(Buttons(w, "Release Center"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public async Task WatchedBuildResolutionRequiresExactProjectAndBuild()
    {
        var other = Guid.NewGuid().ToString("D");
        using var client = Direct(_ => Data(new { data = new { builds = new { byId = ExpoRow(project: other) } } }));
        client.RetryWithSavedCredential(Secret, TestProject.Id);
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await client.WatchBuild(TestProject.Id, BuildId, ct));
        Assert.Null(await client.WatchBuild(other, Guid.NewGuid().ToString("D"), ct));
        Assert.Equal(BuildId, (await client.WatchBuild(other, BuildId, ct))?.Id);
        Assert.Equal(TestProject.Id, client.ActiveId);
    }

    [Fact]
    public async Task ConnectionReadsEffectiveRoleWithoutAnExtraCallOrBillingQuery()
    {
        var calls = 0;
        using var client = Direct(req =>
        {
            calls++;
            var query = QueryText(req);
            Assert.Contains("viewerUserPermission2{effectivePermissions}", query);
            Assert.DoesNotContain("billing", query, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("usageMetrics", query);
            return GrantPage("VIEW", "PUBLISH");
        });
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        Assert.Equal(1, calls);
        Assert.Equal("Developer", page.Access!.Role);
        Assert.False(page.Access.CanReadPayments);
        Assert.DoesNotContain("Access", JsonSerializer.Serialize(page));
    }

    [Fact]
    public async Task RestrictedPermissionFieldRetriesOnlyTheBuildQuery()
    {
        int calls = 0;
        using var client = Direct(req =>
        {
            calls++;
            if (QueryText(req).Contains("viewerUserPermission2"))
                return Data(new { errors = new[] { new { message = Secret, extensions = new { code = "FORBIDDEN" },
                    path = new[] { "app", "byId", "ownerAccount", "viewerUserPermission2" } } } });
            return ExpoPage();
        });
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        Assert.Single(page.Builds);
        Assert.Null(page.Access);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("FORBIDDEN")]
    [InlineData("UNAUTHENTICATED")]
    [InlineData("UNAUTHORIZED")]
    [InlineData("PERMISSION_DENIED")]
    public async Task GraphAccessFailuresAreClassifiedWithoutEchoingPrivateMessages(string code)
    {
        using var client = Direct(_ => GraphDenied(code));
        var failure = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id));
        Assert.DoesNotContain(Secret, failure.Message);
        Assert.False(ExpoFailure.Network(failure));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestrictedOrUnknownAccountBlocksEveryCostEntryAndBudgetPoll(bool missing)
    {
        var dir = Directory.CreateTempSubdirectory();
        new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Save(new(StartPage:"Costs"));
        Assert.True(new BudgetBook(dir.FullName).Set("org",CostTests.Project,new("org","team",CostTests.Project,100,[80])));
        var restrictedCalls = 0;
        var w = ProjectWindow(dir, new Vault { Value = Secret }, req =>
        {
            if (!QueryText(req).Contains("builds(offset:")) restrictedCalls++;
            return missing ? ExpoPage() : GrantPage();
        });
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            Assert.False(Assert.Single(Buttons(w,"Costs")).IsEnabled);
            Assert.Equal(missing ? "Unverified" : "Access denied", NavHelp(w, "Costs"));
            NavKey(w, Key.D7);
            Assert.Equal("Current page", NavHelp(w,"Dashboard"));
            Press(w, "Command palette");
            Assert.Empty(Buttons(w, "Run Costs & budgets"));
            Assert.Single(Buttons(w, "Run Analytics"));
            Press(w, "Run Analytics");
            Assert.Equal("Current page", NavHelp(w,"Analytics"));
            await w.AutoRefresh();
            Press(w, "Settings");
            Assert.True(Has(w, "Builds and analytics"));
            Assert.True(Has(w, "Available"));
            Assert.True(Has(w, missing ? "Effective Expo role · Unavailable" : "Effective Expo role · No account access"));
            Assert.Equal(0, restrictedCalls);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task SwitchingBetweenAccountsRechecksRoleAndClearsPaymentAccess()
    {
        var dir = Directory.CreateTempSubdirectory();
        var server = new CostServer { Admin = true };
        var w = ProjectWindow(dir, new Vault { Value = Secret }, server.Respond);
        try
        {
            await Until(() => Has(w, "Latest available builds"));
            Press(w, "Settings");
            Assert.True(Has(w, "Effective Expo role · Admin"));
            Assert.True(Has(w, "Owner or admin access"));
            Press(w, "Costs");
            await Until(() => Has(w, "2 of 2 priced"));
            await PickProject(w, "field-team");
            await Until(() => ActiveProjectIs(w, "@field-team/field-app"));
            Assert.False(Assert.Single(Buttons(w,"Costs")).IsEnabled);
            Press(w, "Settings");
            Assert.True(Has(w, "Effective Expo role · Unavailable"));
            Assert.False(Has(w, "Owner or admin access"));
            server.Admin = false;
            await PickProject(w, "sample-mobile");
            await Until(() => ActiveProjectIs(w, "@team/sample-mobile"));
            Assert.True(Assert.Single(Buttons(w,"Costs")).IsEnabled);
            Press(w, "Settings");
            Assert.True(Has(w, "Effective Expo role · Viewer"));
            Assert.True(Has(w, "Restricted"));
            Assert.Equal(1, server.CostCalls);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DiagnosticsRechecksPermissionsRedactsIdentityAndUpdatesNavigation()
    {
        var dir = Directory.CreateTempSubdirectory();
        string[] roles = ["ADMIN"];
        var w = ProjectWindow(dir, new Vault {Value = Secret}, _ => GrantPage(roles));
        try
        {
            await Until(() => Has(w,"Latest available builds"));
            Press(w, "Settings");
            Assert.True(Has(w, "Effective Expo role · Admin"));
            roles = ["VIEW","PUBLISH"];
            Press(w, "Run diagnostics");
            await Until(() => Has(w,"Effective Expo role · Developer"));
            Press(w,"Copy report");
            await Until(() => Has(w,"Report copied"));
            var text = await w.Clipboard!.TryGetTextAsync();
            Assert.Contains("Expo role (effective)   Developer",text);
            Assert.Contains("Costs and budgets   Checked on use",text);
            Assert.Contains("Payment history   Restricted",text);
            foreach (var hidden in new[] { Secret, TestProject.Id, BuildId, "sample-mobile", PrivateUrl })
                Assert.DoesNotContain(hidden, text);
            roles = [];
            Press(w,"Run diagnostics");
            await Until(() => !Assert.Single(Buttons(w,"Costs")).IsEnabled);
            Assert.True(Has(w, "Access denied"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task NetworkLossKeepsLocalAnalyticsButDeniedRefreshClearsBuildAccessUntilRecovery()
    {
        var dir = Directory.CreateTempSubdirectory();
        var mode = "ok";
        var w = ProjectWindow(dir, new Vault { Value = Secret }, _ => mode switch
        {
            "network" => throw new HttpRequestException(Secret),
            "denied" => GraphDenied(),
            _ => GrantPage("ADMIN")
        });
        try
        {
            await Until(() => Has(w,"Latest available builds"));
            mode = "network";
            await w.AutoRefresh();
            Assert.Equal("Offline", Connection(w));
            Assert.False(Assert.Single(Buttons(w,"Costs")).IsEnabled);
            Press(w, "Analytics");
            Assert.True(Has(w,"Saved results only"));
            mode = "denied";
            await w.AutoRefresh();
            Assert.Equal("Access denied", Connection(w));
            Assert.True(Has(w,"Expo denied access to this project"));
            Assert.False(Has(w,"Latest available builds"));
            foreach (var page in new[] {"Builds","Favorites","Analytics","Costs"})
                Assert.False(Assert.Single(Buttons(w,page)).IsEnabled);
            NavKey(w,Key.D6);
            Assert.Equal("Current page",NavHelp(w,"Dashboard"));
            Press(w,"Command palette");
            Assert.Empty(Buttons(w,"Run Search builds"));
            Assert.Empty(Buttons(w,"Run Saved filters"));
            Press(w,"Close");
            mode = "ok";
            Press(w,"Refresh");
            await Until(() => Has(w,"Latest available builds"));
            Assert.True(Assert.Single(Buttons(w,"Analytics")).IsEnabled);
            Assert.True(Assert.Single(Buttons(w,"Costs")).IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task UsageDenialDoesNotPollOrDisableAnalyticsAndManualRefreshRetries()
    {
        var dir = Directory.CreateTempSubdirectory();
        var server = new CostServer();
        bool deny = true;
        int requests = 0;
        var w = ProjectWindow(dir, new Vault {Value = Secret}, req =>
        {
            if (QueryText(req).Contains("query BuildUsage"))
            {
                requests++;
                if (deny) return GraphDenied();
            }
            return server.Respond(req);
        });
        try
        {
            await Until(() => Has(w,"Latest available builds"));
            Press(w,"Costs");
            await Until(() => Has(w,"denied usage access"));
            Assert.Equal(0, server.HistoryCalls);
            Assert.False(Assert.Single(Buttons(w,"Costs")).IsEnabled);
            await w.AutoRefresh();
            Assert.Equal(1, requests);
            Assert.True(Assert.Single(Buttons(w,"Analytics")).IsEnabled);
            deny = false;
            Press(w,"Refresh");
            await Until(() => Has(w,"2 of 2 priced"));
            Assert.True(Assert.Single(Buttons(w,"Costs")).IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task AllowedStartupAndRevokedPaymentAccessDoNotExposeOrRetryCharges()
    {
        var dir = Directory.CreateTempSubdirectory();
        new AppPreferences(Path.Combine(dir.FullName,"settings.json")).Save(new(StartPage:"Costs"));
        var server = new CostServer { Admin = true };
        int attempts = 0;
        var w = ProjectWindow(dir, new Vault {Value = Secret}, req =>
        {
            if (QueryText(req).Contains("query PaymentHistory"))
            {
                attempts++;
                return GraphDenied();
            }
            return server.Respond(req);
        });
        try
        {
            await Until(() => Has(w,"2 of 2 priced"));
            Assert.Equal(1,server.CostCalls);
            Assert.Equal(0,attempts);
            Press(w,"Usage details");
            Press(w,"Load payments");
            await Until(() => Has(w,"Payments unavailable. Expo denied access"));
            Assert.False(Assert.Single(Buttons(w,"Load payments")).IsVisible);
            Assert.False(Assert.Single(Buttons(w,"Expo receipts")).IsVisible);
            Press(w,"Close");
            Press(w,"Usage details");
            Assert.Empty(Buttons(w,"Load payments"));
            Assert.Equal(1, attempts);
            Press(w,"Close");
            Press(w,"Settings");
            Assert.True(Has(w,"Restricted"));
            Assert.True(Assert.Single(Buttons(w,"Costs")).IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task DeniedDiagnosticClosesProjectAccessAndRecoveryReloadsBuilds()
    {
        var dir = Directory.CreateTempSubdirectory();
        var deny = false;
        var w = ProjectWindow(dir, new Vault {Value = Secret}, _ =>
            deny ? new HttpResponseMessage(HttpStatusCode.Forbidden) : GrantPage("VIEW","RUN"));
        try
        {
            await Until(() => Has(w,"Latest available builds"));
            Press(w,"Settings");
            deny = true;
            Press(w,"Run diagnostics");
            await Until(() => Has(w,"Expo access denied"));
            Assert.Equal("Access denied",Connection(w));
            Assert.True(Has(w,"Builds loaded   0"));
            Assert.False(Assert.Single(Buttons(w,"Analytics")).IsEnabled);
            deny = false;
            Press(w,"Run diagnostics");
            await Until(() => Has(w,"Expo connected"));
            Assert.True(Has(w,"Effective Expo role · Runner"));
            Assert.True(Assert.Single(Buttons(w,"Analytics")).IsEnabled);
            Press(w,"Builds");
            Assert.True(Has(w,"1 of 1 loaded"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task PermissionLossClosesOpenPaymentDetailsAndStopsBudgetReads()
    {
        var dir = Directory.CreateTempSubdirectory();
        var server = new CostServer { Admin = true };
        Assert.True(new BudgetBook(dir.FullName).Set("org",CostTests.Project,new("org","team",CostTests.Project,100,[80])));
        var w = ProjectWindow(dir, new Vault {Value = Secret}, server.Respond);
        try
        {
            await Until(() => server.HistoryCalls == 1);
            Press(w,"Costs");
            await Until(() => Has(w,"2 of 2 priced"));
            Press(w,"Usage details");
            Press(w,"Load payments");
            await Until(() => Has(w,"Refunded"));
            var before = server.CostCalls;
            server.Deny = true;
            await w.AutoRefresh();
            Assert.False(Has(w,"Refunded"));
            Assert.Empty(Buttons(w,"Usage details"));
            Assert.False(Assert.Single(Buttons(w,"Export CSV")).IsEnabled);
            Assert.False(Assert.Single(Buttons(w,"Set budget")).IsEnabled);
            Press(w,"Notifications");
            Assert.False(Has(w,"Budget threshold reached"));
            await w.AutoRefresh();
            Assert.Equal(before,server.CostCalls);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [Fact]
    public async Task AccountMismatchStopsBeforeUsageAndHistory()
    {
        var server = new CostServer();
        using var client = Direct(server.Respond);
        await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            client.ReadCosts(TestProject.Key, server.Now, TestContext.Current.CancellationToken, "another-account"));
        Assert.Equal(0, server.HistoryCalls);
        Assert.Equal(0, server.PaymentCalls);
    }
}
