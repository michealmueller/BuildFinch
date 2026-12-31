using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace BuildFinch.Tests;

public sealed class ServiceMonitorTests : IDisposable
{
    [Fact]
    public async Task MutingDuringBatchLeavesUnsentOutageEligibleForNextAlert()
    {
        var healthy = new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 5, null);
        var failed = healthy with { Result = "Timeout", Status = null };
        var slow = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var outage = false;
        var monitor = new ServiceMonitor(folder.FullName, default, (uri, _) =>
            !outage ? Task.FromResult(healthy) : uri.Host == "slow.test" ? slow.Task : Task.FromResult(failed));
        var alerts = new List<ActivityItem>();
        monitor.Alert += alerts.Add;
        monitor.Configure(5, true);
        Assert.Null(monitor.Add("First", "https://first.test"));
        Assert.Null(monitor.Add("Slow", "https://slow.test"));
        outage = true;
        var batch = monitor.CheckAll();
        Assert.Equal("Down", monitor.Options.Services[0].State);
        monitor.SetMaintenance(true);
        slow.SetResult(healthy);
        await batch;
        Assert.Empty(alerts);
        Assert.False(new ServiceMonitor(folder.FullName, default).Options.Services[0].Outage!.Announced);
        monitor.SetMaintenance(false);
        await monitor.CheckAll();
        await monitor.CheckAll();
        outage = false;
        await monitor.CheckAll();
        Assert.Equal(["Service down", "Service recovered"], alerts.Select(a => a.Title));
    }

    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    public void Dispose() => folder.Delete(true);

    [Theory]
    [InlineData("file:///app")]
    [InlineData("https://name:password@example.test")]
    [InlineData("https://example.test/status?token=example")]
    [InlineData("https://example.test/#key")]
    [InlineData("http://example.test:0")]
    [InlineData("not an endpoint")]
    public void RejectsUnsafeInputsBeforeSavingOrSending(string url)
    {
        int calls = 0;
        var monitor = new ServiceMonitor(folder.FullName, default, (_, _) => { calls++; throw new Exception(); });
        Assert.NotNull(monitor.Add("Demo", url));
        Assert.Equal(0, calls);
        Assert.Empty(folder.GetFiles());
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, "Connection failed")]
    [InlineData(HttpRequestError.NameResolutionError, "DNS failure")]
    [InlineData(HttpRequestError.InvalidResponse, "Request failed")]
    [InlineData(null, "Timeout")]
    public async Task TransportFailuresNeverExposeExceptionDetails(HttpRequestError? error, string expected)
    {
        using var client = new HttpClient(new Handler(_ =>
        {
            if (error == null) throw new TaskCanceledException("sensitive timeout details");
            throw new HttpRequestException(error.Value, "sensitive network details");
        }));
        var result = await ServiceProbe.Request(client, new Uri("https://example.test"), TestContext.Current.CancellationToken);
        Assert.Null(result.Status);
        Assert.Equal(expected, result.Result);
    }

    [Theory]
    [InlineData(199, 10, "Down")]
    [InlineData(200, 999, "Healthy")]
    [InlineData(299, 1000, "Slow")]
    [InlineData(300, 1, "Down")]
    public void StatusAndLatencyBoundaries(int code, long latency, string expected)
    {
        var reading = new ServiceReading(DateTimeOffset.UtcNow, "test", code, latency, null);
        Assert.Equal(expected, reading.State);
    }

    [Fact]
    public void UnreadableSettingsAndStorageFailuresAreVisibleAndRecoverable()
    {
        var path = Path.Combine(folder.FullName, "service-monitor.json");
        File.WriteAllText(path, "{broken");
        var session = new ServiceMonitor(folder.FullName, default);
        Assert.Empty(session.Options.Services);
        Assert.Contains("Could not read", session.Warning);
        File.Delete(path);
        Directory.CreateDirectory(path);
        session.Configure(15, true);
        Assert.Contains("Could not update", session.Warning);
        Directory.Delete(path);
        session.Configure(5, false);
        Assert.Null(session.Warning);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Configure(0, true));
    }

    [Fact]
    public async Task RestoringSavedServicesFiltersInvalidAndDuplicateEntries()
    {
        MonitoredService Entry(string url) => new("Demo", url, false, []);
        var valid = Entry("https://example.test/health");
        new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new(
            [valid, valid, Entry("file:///invalid"), Entry("https://example.test/?key=example"), null!]));
        var calls = new List<Uri>();
        var session = new ServiceMonitor(folder.FullName, default, (url, _) =>
        {
            calls.Add(url);
            throw new InvalidOperationException("private details");
        });
        await session.CheckAll();
        Assert.Equal(valid.Url, Assert.Single(calls).AbsoluteUri);
        Assert.Equal("Check failed", Assert.Single(session.Options.Services).Latest!.Result);
        Assert.DoesNotContain("private details", File.ReadAllText(Path.Combine(folder.FullName, "service-monitor.json")));
    }

    [AvaloniaFact]
    public async Task QueuedChecksRespectConcurrencyPauseAndShutdown()
    {
        using var stop = new CancellationTokenSource();
        var services = Enumerable.Range(0, 6).Select(i =>
            new MonitoredService($"Demo {i}", $"https://demo{i}.test/", false, [])).ToArray();
        Assert.True(new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new(services)));
        var first = new TaskCompletionSource<ServiceReading>();
        var queuedStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();
        var session = new ServiceMonitor(folder.FullName, stop.Token, (url, ct) =>
        {
            calls.Add(url.Host);
            if (url.Host == "demo0.test") return first.Task;
            if (url.Host == "demo5.test") queuedStarted.TrySetResult();
            return gate.Task.WaitAsync(ct);
        });
        var batch = session.CheckAll();
        try
        {
            Assert.Equal(4, calls.Count);
            // Release a slot, then pause its next waiter before yielding the dispatcher.
            session.Change(services[0], remove: true);
            first.SetResult(new(DateTimeOffset.UtcNow, "HTTP 200", 200, 1, null));
            session.Change(services[4], remove: false);
            await queuedStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            stop.Cancel();
            await batch.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(["demo0.test", "demo1.test", "demo2.test", "demo3.test", "demo5.test"], calls);
        Assert.False(session.Checking);
        Assert.All(session.Options.Services, s => Assert.Empty(s.History));
    }

    [Fact]
    public async Task LoopbackUsesAnonymousGetAndReportsRedirectWithoutFollowingIt()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var check = ServiceProbe.Check(new Uri($"http://{listener.LocalEndpoint}/health"), timeout.Token);
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        Assert.StartsWith("GET /health ", await reader.ReadLineAsync(timeout.Token));
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } header)
        {
            Assert.DoesNotContain("Authorization:", header, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Cookie:", header, StringComparison.OrdinalIgnoreCase);
        }
        await stream.WriteAsync("HTTP/1.1 302 Found\r\nLocation: /login\r\nContent-Length: 100\r\n\r\n"u8.ToArray(), timeout.Token);
        var result = await check;
        Assert.Equal(302, result.Status);
        Assert.False(result.Up);
        Assert.Null(result.Expires);
    }

    [Fact]
    public async Task UntrustedLoopbackCertificateShowsExpiryButFailsTheCheck()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddHours(-1), now.AddDays(7));
        // Windows Schannel needs a key handle from the platform certificate loader.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var check = ServiceProbe.Check(new Uri($"https://{listener.LocalEndpoint}/health"), timeout.Token,
            inspection: new WebInspection());
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var tls = new SslStream(peer.GetStream());
        try
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
        {
            // The client rejecting the certificate may also end the server handshake.
            peer.Close();
        }
        var result = await check;
        Assert.Contains(result.Inspection, r => r.Check == "Certificate chain" && r.Status == "Invalid" &&
            r.Detail.Contains("localhost"));
        Assert.False(result.Up);
        Assert.Equal("TLS failure", result.Result);
        Assert.True(result.Expiring);
        Assert.Equal(certificate.NotAfter.ToUniversalTime(), result.Expires!.Value.UtcDateTime);
    }

    [Fact]
    public async Task ExistingProfilesKeepDefaultsAndOriginalLatencyClassifications()
    {
        File.WriteAllText(Path.Combine(folder.FullName, "service-monitor.json"), """
            {"Minutes":5,"Alerts":true,"Services":[{"Name":"Legacy","Url":"https://old.test/","Paused":false,
              "History":[{"At":"2026-01-01T00:00:00Z","Result":"HTTP 200","Status":200,"Milliseconds":1000}]}]}
            """);
        var session = new ServiceMonitor(folder.FullName, default, (_, _) =>
            Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 1000, null)));
        var service = Assert.Single(session.Options.Services);
        Assert.Equal(new ServiceRules(), service.Rules);
        Assert.Equal("Ungrouped", service.GroupName);
        Assert.Equal("Slow", service.State);
        var rules = new ServiceRules("Production", 1200, 2, 3);
        Assert.Null(session.SetRules(service, rules));
        await session.CheckOne(service.Url);
        var saved = Assert.Single(new ServiceMonitor(folder.FullName, default).Options.Services);
        Assert.Equal(rules, saved.Rules);
        Assert.Equal(["Slow", "Healthy"], saved.History.Select(r => r.State));
    }

    [Fact]
    public async Task ServiceMonitorRestoresOnlyTheCurrentFailureStreakFromLegacyHistory()
    {
        var now = DateTimeOffset.UtcNow;
        ServiceReading Failure(int minutes) => new(now.AddMinutes(-minutes), "HTTP 503", 503, 8, null);
        var success = new ServiceReading(now.AddMinutes(-15), "HTTP 200", 200, 100, null);
        var service = new MonitoredService("Legacy", "https://legacy.test/", false,
            [Failure(20), success, Failure(10), Failure(5)]);
        new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new([service], Alerts: true));
        var current = Failure(0);
        var session = new ServiceMonitor(folder.FullName, default, (_, _) => Task.FromResult(current));
        var alerts = new List<ActivityItem>();
        session.Alert += alerts.Add;
        Assert.Equal(new ServiceOutage(now.AddMinutes(-10), 2, true), Assert.Single(session.Options.Services).Outage);
        await session.CheckAll();
        Assert.Empty(alerts);
        current = success with { At = now.AddMinutes(5) };
        await session.CheckAll();
        Assert.Contains("15 min since first failure", Assert.Single(alerts).Description);
    }

    [Fact]
    public void InvalidRulesNeverSendRequestsOrReplaceValidSettings()
    {
        int calls = 0;
        var session = new ServiceMonitor(folder.FullName, default, (_, _) =>
            Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, ++calls, null)));
        Assert.Null(session.Add("API", "https://api.test"));
        var original = Assert.Single(session.Options.Services);
        ServiceRules[] invalid = [new("bad\nname"), new(new string('x', 33)), new("All groups"), new("ungrouped"),
            new(SlowAfterMs: 0), new(SlowAfterMs: 2000, TimeoutSeconds: 2), new(TimeoutSeconds: 0),
            new(TimeoutSeconds: 61), new(AlertAfter: 0), new(AlertAfter: 11)];
        foreach (var rules in invalid)
        {
            Assert.NotNull(session.Add("Other", "https://other.test", rules));
            Assert.NotNull(session.SetRules(original, rules));
        }
        Assert.Same(original, Assert.Single(session.Options.Services));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task SingleChecksRespectPauseRemovalAndExistingRequests()
    {
        var a = new MonitoredService("A", "https://a.test/", false, []);
        var b = new MonitoredService("B", "https://b.test/", true, []);
        new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new([a, b]));
        var response = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();
        var session = new ServiceMonitor(folder.FullName, default, (url, _) =>
        {
            calls.Add(url.Host);
            return response.Task;
        });
        var running = session.CheckOne(a.Url);
        Assert.True(session.IsChecking(a.Url));
        await session.CheckOne(a.Url);
        await session.CheckOne(b.Url);
        Assert.Null(session.SetRules(a, new("Staging", 250)));
        response.SetResult(new(DateTimeOffset.UtcNow, "HTTP 200", 200, 350, null));
        await running;
        Assert.False(session.Checking);
        Assert.Equal("Healthy", session.Options.Services[0].State);
        await session.CheckOne(a.Url);
        Assert.Equal("Slow", session.Options.Services[0].State);
        session.Change(a, remove: true);
        await session.CheckOne(a.Url);
        Assert.Equal(["a.test", "a.test"], calls);
        Assert.Empty(Assert.Single(session.Options.Services).History);
    }

    [Fact]
    public async Task PerServiceTimeoutAppliesToTheFirstRequest()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var session = new ServiceMonitor(folder.FullName, stop.Token);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Changed += () =>
        {
            if (session.Options.Services.FirstOrDefault()?.Latest != null) done.TrySetResult();
        };
        Assert.Null(session.Add("Local", $"http://{listener.LocalEndpoint}/", new("Test", 500, 1)));
        using var peer = await listener.AcceptTcpClientAsync(stop.Token);
        await done.Task.WaitAsync(stop.Token);
        Assert.Equal("Timeout", Assert.Single(session.Options.Services).Latest!.Result);
    }

    [Fact]
    public async Task AlertThresholdSurvivesRestartAndRecoversOnlyAfterAnAnnouncedOutage()
    {
        var alerts = new List<ActivityItem>();
        var now = DateTimeOffset.UtcNow;
        var failure = new ServiceReading(now, "HTTP 503", 503, 5, now.AddDays(20));
        var success = new ServiceReading(now.AddMinutes(5), "HTTP 200", 200, 120, now.AddDays(20));
        var result = failure;
        ServiceMonitor Start()
        {
            var monitor = new ServiceMonitor(folder.FullName, default, (_, _) => Task.FromResult(result));
            monitor.Alert += alerts.Add;
            return monitor;
        }
        var session = Start();
        session.Configure(5, true);
        Assert.Null(session.Add("Checkout", "https://checkout.test", new("Production", AlertAfter: 3)));
        Assert.Equal("Down", Assert.Single(session.Options.Services).State);
        result = success;
        await session.CheckAll();
        result = failure with { At = now.AddMinutes(10) };
        await session.CheckAll();
        await session.CheckAll();
        Assert.Empty(alerts);
        session = Start();
        await session.CheckAll();
        Assert.Contains("Checkout · Production · HTTP 503 · 3 consecutive failures", Assert.Single(alerts).Description);
        Assert.Contains("Last OK", alerts.Single().Description);
        for (int i = 0; i < 61; i++) await session.CheckAll();
        session = Start();
        result = success with { At = now.AddMinutes(25) };
        await session.CheckAll();
        await session.CheckAll();
        Assert.Equal(["Service down", "Service recovered"], alerts.Select(a => a.Title));
        Assert.Contains("120 ms · 15 min since first failure", alerts.Last().Description);
        Assert.All(alerts, a => Assert.DoesNotContain("checkout.test", a.Description));
    }

    [Fact]
    public async Task CertificateWarningsDoNotWaitForTheFailureThreshold()
    {
        var now = DateTimeOffset.UtcNow;
        var session = new ServiceMonitor(folder.FullName, default, (_, _) =>
            Task.FromResult(new ServiceReading(now, "TLS failure", null, 5, now.AddDays(3))));
        var alerts = new List<ActivityItem>();
        session.Alert += alerts.Add;
        session.Configure(1, true);
        Assert.Null(session.Add("Test", "https://test.example", new(AlertAfter: 3)));
        await session.CheckAll();
        Assert.Equal("Certificate expiring", Assert.Single(alerts).Title);
        await session.CheckAll();
        Assert.Equal("Service down", alerts.Last().Title);
    }

    [Fact]
    public async Task HistoryAlertsPauseAndStorageSurviveRestart()
    {
        var now = DateTimeOffset.UtcNow;
        var result = new ServiceReading(now, "HTTP 200", 200, 1200, now.AddDays(30));
        var session = new ServiceMonitor(folder.FullName, default, (_, _) => Task.FromResult(result));
        var alerts = new List<ActivityItem>();
        session.Alert += alerts.Add;
        session.Configure(1, true);
        Assert.Null(session.Add("Demo", "https://example.test"));
        Assert.NotNull(session.Add("Duplicate", "https://EXAMPLE.test/"));
        Assert.True(session.Options.Services.Single().Latest!.Slow);
        result = result with { Expires = now.AddDays(14) };
        await session.CheckAll();
        await session.CheckAll();
        result = result with { Status = 503, Result = "HTTP 503" };
        await session.CheckAll();
        await session.CheckAll();
        result = result with { Status = 204, Result = "HTTP 204" };
        await session.CheckAll();
        Assert.Equal(["Certificate expiring", "Service down", "Service recovered"], alerts.Select(a => a.Title));
        Assert.All(alerts, a => Assert.DoesNotContain("example.test", a.Description));
        for (int i = 0; i < 60; i++) await session.CheckAll();
        session.Change(session.Options.Services.Single(), remove: false);
        var restored = new ServiceMonitor(folder.FullName, default);
        var saved = Assert.Single(restored.Options.Services);
        Assert.True(saved.Paused);
        Assert.Equal(60, saved.History.Length);
        Assert.True(restored.Options.Alerts);
        Assert.Equal(1, restored.Options.Minutes);
        restored.Change(saved, remove: true);
        Assert.Empty(new ServiceMonitor(folder.FullName, default).Options.Services);
    }

    [Fact]
    public async Task RenameKeepsAnActiveCheckAndUsesTheNewNameForAlerts()
    {
        var original = new MonitoredService("Demo", "https://demo.test/", false, []);
        Assert.True(new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new([original], Alerts: true)));
        var response = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var session = new ServiceMonitor(folder.FullName, default, (_, _) => { calls++; return response.Task; });
        var alerts = new List<ActivityItem>();
        session.Alert += alerts.Add;
        var batch = session.CheckAll();
        Assert.Null(session.Rename(original, "  Checkout  "));
        var duplicate = session.CheckAll();
        Assert.Equal(1, calls);
        response.SetResult(new(DateTimeOffset.UtcNow, "HTTP 503", 503, 7, null));
        await Task.WhenAll(batch, duplicate);
        Assert.StartsWith("Checkout · ", Assert.Single(alerts).Description);
        Assert.False(session.Checking);

        // The edit dialog may still hold a row from before the result arrived.
        Assert.Null(session.Rename(original, "Store"));
        var saved = Assert.Single(new ServiceMonitor(folder.FullName, default).Options.Services);
        Assert.Equal("Store", saved.Name);
        Assert.Equal(original.Url, saved.Url);
        Assert.Equal(503, Assert.Single(saved.History).Status);
    }

    [Fact]
    public void InvalidRenameLeavesTheExistingServiceUnchanged()
    {
        var session = new ServiceMonitor(folder.FullName, default, (_, _) =>
            Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 1, null)));
        Assert.Null(session.Add("Demo", "https://example.test"));
        var original = Assert.Single(session.Options.Services);
        foreach (var invalid in new[] { "   ", "Invalid\nname", new string('x', 49) })
            Assert.NotNull(session.Rename(original, invalid));
        Assert.Same(original, Assert.Single(session.Options.Services));
        session.Change(original, remove: true);
        Assert.NotNull(session.Rename(original, "Gone"));
        Assert.Empty(session.Options.Services);
    }

    [Fact]
    public async Task CanceledCheckCannotClearOrOverwriteAReplacementAtTheSameUrl()
    {
        var original = new MonitoredService("Demo", "https://demo.test/", false, []);
        Assert.True(new LocalFile<MonitorOptions>(folder.FullName, "service-monitor.json").Save(new([original])));
        using var stop = new CancellationTokenSource();
        var old = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<ServiceReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var session = new ServiceMonitor(folder.FullName, stop.Token, (_, ct) =>
            ++calls == 1 ? old.Task : next.Task.WaitAsync(ct));
        var batch = session.CheckAll();
        session.Change(original, remove: true);
        Assert.Null(session.Add("Replacement", original.Url));
        old.SetResult(new(DateTimeOffset.UtcNow, "HTTP 503", 503, 10, null));
        await batch;
        Assert.True(session.Checking);
        Assert.Empty(Assert.Single(session.Options.Services).History);
        Assert.Equal(2, calls);
        stop.Cancel();
    }

    [Fact]
    public async Task InFlightChecksDoNotOverlapAndRemovalCancelsThem()
    {
        var response = new TaskCompletionSource<ServiceReading>();
        int calls = 0;
        CancellationToken token = default;
        var monitor = new ServiceMonitor(folder.FullName, default, (_, ct) =>
        {
            calls++;
            token = ct;
            return response.Task;
        });
        monitor.Add("Demo", "https://example.test");
        await monitor.CheckAll();
        Assert.Equal(1, calls);
        monitor.Change(monitor.Options.Services.Single(), remove: true);
        Assert.True(token.IsCancellationRequested);
        response.SetResult(new(DateTimeOffset.UtcNow, "HTTP 200", 200, 1, null));
        Assert.Empty(monitor.Options.Services);
    }
}

public partial class WindowTests
{
    [AvaloniaFact]
    public async Task RetentionTimerSurvivesRemovingLastDomainWatchWithPausedServices()
    {
        var dir = Directory.CreateTempSubdirectory();
        var service = new MonitoredService("Paused", "https://paused.test/", true, []);
        Assert.True(new LocalFile<MonitorOptions>(dir.FullName, "service-monitor.json")
            .Save(new([service]) { RetentionDays = 1 }));
        Assert.True(new LocalFile<DomainWatch[]>(dir.FullName, "domain-watches.json")
            .Save([new("demo.test", "", 6, 7, false, false, true, [])]));
        var w = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            Assert.False(w.ServiceTimer.IsEnabled);
            Assert.True(w.PruneTimer.IsEnabled);
            Assert.Equal(TimeSpan.FromHours(1), w.PruneTimer.Interval);
            Press(w, "Open Domain Health");
            Find<Expander>(w).Single(e => Equals(e.Header, "Scheduled domain monitoring")).IsExpanded = true;
            await Until(() => Buttons(w, "Remove").Length == 1);
            Press(w, "Remove");
            Press(w, "Delete history and stop");
            Assert.Empty(Buttons(w, "Remove"));
            Assert.True(w.PruneTimer.IsEnabled);
        }
        finally { w.Quit(); dir.Delete(true); }
        Assert.False(w.PruneTimer.IsEnabled);
    }

    [AvaloniaFact]
    public async Task ServiceMonitorGroupsFiltersAndChecksOnlyTheSelectedService()
    {
        var dir = Directory.CreateTempSubdirectory();
        var calls = new List<string>();
        EnableHome(dir);
        var w = new MainWindow(Direct(), vault: new Vault { FailRead = true },
            historyFile: Path.Combine(dir.FullName, "downloads.json"), store: new Favorites(dir.FullName),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            serviceProbe: (uri, _) =>
            {
                calls.Add(uri.Host);
                return Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 350, null));
            });
        try
        {
            w.Width = w.MinWidth;
            w.Show();
            Press(w, "Open Service Monitor");
            TextBox Input(string field) => Find<TextBox>(w).Single(b => AutomationProperties.GetName(b) == field && b.IsEffectivelyVisible);
            ComboBox FilterBy(string field) => Find<ComboBox>(w).Single(b => AutomationProperties.GetName(b) == field);
            void Add(string name, string url)
            {
                Input("Service name").Text = name;
                Input("Service URL").Text = url;
                Press(w, "Add service");
            }
            var advanced = Assert.Single(Find<Expander>(w));
            advanced.IsExpanded = true;
            await Until(() => Find<TextBox>(w).Any(b => AutomationProperties.GetName(b) == "New service · Service group" && b.IsEffectivelyVisible));
            Input("New service · Service group").Text = " Production ";
            Input("New service · Slow at (ms)").Text = "350";
            Add("Checkout API", "https://checkout.test/health");
            Add("Inventory", "https://inventory.test/health");
            await Until(() => Has(w, "1 slow") && Has(w, "1 healthy"));
            Assert.True(Has(w, "Next check in"));
            Assert.True(Has(w, "Avg 350 ms"));
            Assert.True(Has(w, "uptime"));
            using var frame = w.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.True(Assert.Single(Buttons(w, "Check Checkout API")).Bounds.Width > 0);
            FilterBy("Filter by group").SelectedItem = "Production";
            Assert.Empty(Buttons(w, "Check Inventory"));
            FilterBy("Filter by status").SelectedItem = "Healthy";
            Assert.True(Has(w, "No services match"));
            FilterBy("Filter by status").SelectedItem = "Slow";
            Press(w, "Check Checkout API");
            Assert.Equal(["checkout.test", "inventory.test", "checkout.test"], calls);
            Press(w, "Check settings");
            Input("Timeout (seconds)").Text = "0";
            Press(w, "Save settings");
            Assert.True(Has(w, "Enter a timeout"));
            Input("Timeout (seconds)").Text = "2";
            Input("Service group").Text = "Staging";
            Input("Failures before alert").Text = "3";
            Press(w, "Save settings");
            await Until(() => Has(w, "Staging"));
            Assert.Equal("All groups", FilterBy("Filter by group").SelectedItem);
            Assert.Equal("Slow", FilterBy("Filter by status").SelectedItem);
            Assert.Equal(new ServiceRules("Staging", 350, 2, 3),
                new ServiceMonitor(dir.FullName, default).Options.Services[0].Rules);
            Press(w, "Clear filters");
            Input("Search services").Text = "INVENTORY.TEST";
            await Until(() => Buttons(w, "Check Checkout API").Length == 0);
            Assert.Single(Buttons(w, "Check Inventory"));
            Press(w, "Pause");
            await Until(() => Has(w, "1 paused"));
            Assert.False(Assert.Single(Buttons(w, "Check Inventory")).IsEnabled);
            Press(w, "Clear filters");
            Assert.Single(Buttons(w, "Check Checkout API"));
            Assert.Equal(3, calls.Count);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ServiceMonitorTimerChecksWhileHiddenAndStopsOnPauseAndQuit()
    {
        var dir = Directory.CreateTempSubdirectory();
        var alerts = new List<ActivityItem>();
        var code = 200;
        EnableHome(dir);
        var w = new MainWindow(Direct(), vault: new Vault { FailRead = true }, popup: alerts.Add,
            historyFile: Path.Combine(dir.FullName, "downloads.json"), store: new Favorites(dir.FullName),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
            serviceProbe: (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, $"HTTP {code}", code, 5, null)));
        try
        {
            w.Show();
            Press(w, "Open Service Monitor");
            Assert.False(w.ServiceTimer.IsEnabled);
            Check(w, "Desktop alerts").IsChecked = true;
            Find<TextBox>(w).Single(b => AutomationProperties.GetName(b) == "Service name").Text = "Demo";
            Find<TextBox>(w).Single(b => AutomationProperties.GetName(b) == "Service URL").Text = "https://demo.test";
            Press(w, "Add service");
            Assert.Equal(TimeSpan.FromMinutes(5), w.ServiceTimer.Interval);
            Find<ComboBox>(w).Single(b => AutomationProperties.GetName(b) == "Check interval").SelectedIndex = 2;
            Assert.Equal(TimeSpan.FromMinutes(15), w.ServiceTimer.Interval);
            Press(w, "Back to Home");
            w.SendToTray();
            code = 503;
            w.ServiceTimer.Interval = TimeSpan.FromMilliseconds(50);
            await Until(() => alerts.Count == 1);
            Assert.Equal("Service down", alerts[0].Title);
            Assert.True(!w.IsVisible || w.WindowState == WindowState.Minimized);
            Assert.False(w.RefreshTimer.IsEnabled);
            w.RestoreFromTray();
            Press(w, "Open Service Monitor");
            Assert.True(Has(w, "1 down"));
            Press(w, "Remove");
            Press(w, "Cancel");
            Press(w, "Pause");
            Assert.False(w.ServiceTimer.IsEnabled);
            await Until(() => Buttons(w, "Resume").Length == 1);
            code = 200;
            Press(w, "Resume");
            Assert.True(w.ServiceTimer.IsEnabled);
            Assert.Equal("Service recovered", alerts.Last().Title);
        }
        finally { w.Quit(); dir.Delete(true); }
        Assert.False(w.ServiceTimer.IsEnabled);
    }

    [AvaloniaFact]
    public async Task ServiceMonitorIsIndependentOfExpoAndKeepsCheckingAfterRelaunch()
    {
        var dir = Directory.CreateTempSubdirectory();
        int calls = 0;
        MainWindow StartMonitor()
        {
            EnableHome(dir);
            var window = new MainWindow(Direct(), vault: new Vault { FailRead = true },
                historyFile: Path.Combine(dir.FullName, "downloads.json"), store: new Favorites(dir.FullName),
                settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")),
                serviceProbe: (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow,
                    "HTTP 200", 200, ++calls, DateTimeOffset.UtcNow.AddDays(40))));
            window.Show();
            return window;
        }
        var w = StartMonitor();
        try
        {
            Press(w, "Open Service Monitor");
            Assert.Single(Buttons(w, "Updates"));
            Assert.Empty(Buttons(w, "Builds"));
            TextBox Field(string name) => Find<TextBox>(w).Single(b => AutomationProperties.GetName(b) == name);
            Field("Service name").Text = "Demo";
            Field("Service URL").Text = "https://example.test/health";
            Press(w, "Add service");
            await Until(() => Has(w, "1 healthy") && Has(w, "TLS expires"));
            Press(w, "Check now");
            Assert.Equal(2, calls);
            Press(w, "History");
            Assert.True(Has(w, "Hide history"));
            Press(w, "Pause");
            await Until(() => !Buttons(w, "Check now").Single().IsEnabled);
            Press(w, "Rename");
            Assert.Equal("Demo", Field("New service name").Text);
            Field("New service name").Text = "Discard this";
            Press(w, "Cancel");
            Press(w, "Rename");
            Assert.Equal("Demo", Field("New service name").Text);
            Field("New service name").Text = "   ";
            Press(w, "Save name");
            Assert.True(Has(w, "Enter a service name"));
            Field("New service name").Text = "Checkout API";
            NavKey(w, Key.Enter, false);
            await Until(() => Has(w, "Checkout API"));
            Assert.True(Has(w, "Hide history"));
            Assert.True(Has(w, "2 checks"));
            Assert.False(w.ServiceTimer.IsEnabled);
            Assert.Equal(2, calls);
            Press(w, "Resume");
            Assert.Equal(3, calls);
            Check(w, "Keep running on close").IsChecked = true;
            Press(w, "Back to Home");
            Assert.True(w.CanHideOnClose(WindowCloseReason.WindowClosing));
            w.Quit();
            w = StartMonitor();
            await Until(() => calls == 4);
            Assert.False(w.RefreshTimer.IsEnabled);
            Press(w, "Open Service Monitor");
            Assert.True(Has(w, "Checkout API"));
            Assert.True(Has(w, "4 checks"));
            Press(w, "Remove");
            Press(w, "Confirm removal");
            await Until(() => Has(w, "No services yet"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
