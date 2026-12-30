using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DnsClient;
using BuildFinch;

sealed class SmokeApp : Application
{
    [STAThread]
    public static int Main(string[] args) => AppBuilder.Configure<SmokeApp>().UsePlatformDetect()
        .WithInterFont().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var folder = Directory.CreateTempSubdirectory("buildfinch-domain-");
        var report = Path.Combine(folder.FullName, "report.json");
        var expiry = DateTimeOffset.UtcNow.AddDays(30);
        var fixture = new DomainHealth(Query, (_, _) => Task.FromResult(
            new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 1, expiry)));
        var window = new MainWindow(new ExpoClient(), vault: new MemoryVault(), picker: _ => Task.FromResult<string?>(report),
            store: new Favorites(folder.FullName), historyFile: Path.Combine(folder.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(folder.FullName, "notifications.json")), domainChecks: fixture,
            serviceProbe: (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 41, expiry)));
        desktop.MainWindow = window;
        window.Opened += (_, _) => Dispatcher.UIThread.Post(async () =>
        {
            int code = 1;
            try
            {
                await Exercise(window, report);
                SessionSmoke(folder.FullName);
                Console.WriteLine($"Passed native Domain Health smoke on {Environment.OSVersion}");
                code = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                window.Quit();
                folder.Delete(true);
                desktop.Shutdown(code);
            }
        });
        base.OnFrameworkInitializationCompleted();
    }

    static void SessionSmoke(string root)
    {
        // This is a disposable process. Exercise isolation only after the regular profile tests.
        var profile = Path.Combine(root, "private");
        var existing = new LocalFile<string>(profile, "catalog.json");
        existing.Save("existing");
        PrivateSession.Start();
        if (existing.Read() != null) throw new Exception("Read saved profile");
        existing.Save("session");
        if (existing.Read() != "session") throw new Exception("Missing session item");
        var favorites = new Favorites(Path.Combine(profile, "favorites"));
        favorites.Set("project", "sample", true);
        if (!favorites.Read("project").Contains("sample")) throw new Exception("Missing favorite");
        new AppPreferences(Path.Combine(profile, "settings.json")).Save(new());
        new AlertPreferences(Path.Combine(profile, "notifications.json")).Save(new());
        new ServiceMonitor(profile, default).Configure(1, true);
        PrivacyStorage.Clear(profile, LocalCategory.Catalogs);
        if (existing.Read() != null || Directory.GetFiles(profile, "*", SearchOption.AllDirectories).Length != 1 ||
            !File.ReadAllText(Path.Combine(profile, "catalog.json")).Contains("existing"))
            throw new Exception("Session modified saved profile");
    }

    static Task<DomainAnswer> Query(string name, QueryType type, Resolver resolver, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var value = (name, type) switch
        {
            ("mail.example.test", QueryType.TXT) => "v=spf1 include:_spf.%{d2} -all",
            ("_smtp._tls.mail.example.test", QueryType.TXT) => "v=TLSRPTv1; rua=mailto:reports@example.test",
            ("_mta-sts.mail.example.test", QueryType.TXT) => "v=STSv1; id=234",
            ("_spf.example.test", QueryType.TXT) => "v=spf1 mx -all",
            ("_dmarc.example.test", QueryType.TXT) => "v=DMARC1; p=none; sp=reject; psd=n",
            ("key._domainkey.mail.example.test", QueryType.TXT) => "v=DKIM1; k=ed25519; p=AA==",
            ("2.0.0.127.psbl.surriel.com", QueryType.A) => "127.0.0.2",
            ("2.0.0.127.dnsbl.dronebl.org", QueryType.A) => "127.0.0.1",
            _ => null
        };
        return Task.FromResult(value != null ? new DomainAnswer(DnsState.Found, new DomainRecord(value, 60)) :
            new DomainAnswer(name.EndsWith(".test") ? DnsState.Missing : DnsState.Nonexistent));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);

    static async Task CheckCaption(MainWindow window)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var search = window.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Command palette");
        // Hit testing uses the last rendered visual tree, including after switching styles.
        while (!window.GetVisualsAt(new Point(window.Bounds.Width / 2, 20)).Any(v => search.IsVisualAncestorOf(v)))
            await Task.Delay(25, timeout.Token);
        var handle = window.TryGetPlatformHandle()!.Handle;
        const uint WM_NCHITTEST = 0x0084;
        void Check(string name, PixelPoint p, int expected)
        {
            var hit = SendMessage(handle, WM_NCHITTEST, 0, (p.Y << 16) | (p.X & 0xffff));
            if (hit != expected) throw new Exception($"{name} returned hit test {hit}, expected {expected}");
        }
        Check("Title drag", window.PointToScreen(new Point(170, 20)), 2);
        // Check the native targets Windows uses for caption actions and Snap Layouts.
        foreach (var (name, expected) in new[] { ("Command palette", 1), ("Minimize window", 8),
            ("Maximize window", 9), ("Close window", 20) })
        {
            var button = window.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            var p = button.PointToScreen(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
            Check(name, p, expected);
        }
    }

    static async Task Exercise(MainWindow window, string report)
    {
        IEnumerable<T> Find<T>() => window.GetLogicalDescendants().OfType<T>();
        void Click(string name)
        {
            var button = Find<Button>().Single(b => AutomationProperties.GetName(b) == name);
            if (!button.IsEffectivelyEnabled || !button.IsEffectivelyVisible) throw new Exception("Inactive " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Wait(string text)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!Find<TextBlock>().Any(t => t.Text?.Contains(text) == true)) await Task.Delay(50, timeout.Token);
        }
        await Wait("Use a personal token");
        Click("Tools");
        await Wait("Domain Health");
        window.UpdateLayout();
        await CheckCaption(window);
        Click("Settings");
        var style = Find<ComboBox>().Single(c => c.Items.Contains("Frameless"));
        style.SelectedItem = "System";
        window.UpdateLayout();
        if (Find<Grid>().Single(c => c.Name == "BuildFinchTitleBar").IsEffectivelyVisible)
            throw new Exception("System mode retained the custom title bar");
        style.SelectedItem = "Frameless";
        window.UpdateLayout();
        await CheckCaption(window);
        Click("Tools");
        Click("Open Domain Health");
        await Wait("IP reputation");
        var optional = Find<Expander>().Single(e => e.Header?.ToString()?.StartsWith("Optional domain") == true);
        optional.IsExpanded = true;
        var dnssec = Find<CheckBox>().Single(b => b.Content?.ToString()?.Contains("DNSSEC") == true);
        if (dnssec.IsChecked == true) throw new Exception("External lookup enabled by default");
        dnssec.IsChecked = true;
        optional.IsExpanded = false;
        if (dnssec.IsChecked == true) throw new Exception("Lookup still enabled");
        Find<CheckBox>().Single(b => b.Content?.ToString()?.StartsWith("Compare DNS") == true).IsChecked = true;
        Find<TextBox>().Single(t => t.Watermark == "Domain or IP address").Text = "mail.example.test";
        Find<TextBox>().Single(t => t.Watermark == "DKIM selector (optional)").Text = "key";
        Click("Run checks");
        await Wait("Results for mail.example.test");
        await Wait("2 DNS terms");
        await Wait("Inherited from example.test");
        await Wait("Overview");
        await Wait("reporting destinations");
        Click("Run checks");
        await Wait("No changes detected");
        var watch = Find<Expander>().Single(e => e.Header?.ToString() == "Scheduled domain monitoring");
        watch.IsExpanded = true;
        await Task.Delay(100);
        Click("Start monitoring");
        await Wait("Last check");
        Click("Pause");
        Click("Remove");
        Click("Delete history and stop");
        watch.IsExpanded = false;
        Find<TextBox>().Single(t => t.Watermark == "Public sending IPv4 address").Text = "1.2.3.4";
        Click("Check reputation");
        await Wait("Not listed");
        Click("Export JSON");
        await Wait("Redacted report saved");
        var json = await File.ReadAllTextAsync(report);
        if (!json.Contains("Consistent") || !json.Contains("Reject") || !json.Contains("Invalid") || !json.Contains("Not listed") ||
            json.Contains("example.test") || json.Contains("1.2.3.4")) throw new Exception("Unexpected report");
        Click("Add to Service Monitor");
        await Wait("Added to Service Monitor");
        Click("Export PDF");
        await Wait("Saved redacted PDF.");
        if (!(await File.ReadAllBytesAsync(report)).AsSpan().StartsWith("%PDF"u8)) throw new Exception("Invalid PDF");
        Click("Back to Tools");
        Click("Open Service Monitor");
        await Wait("mail.example.test");
        Click("History");
        await Wait("Response time by period");
        Click("Maintenance");
        await Wait("Daily maintenance");
        Click("Save schedule");
        Click("Reports");
        await Wait("Availability reports");
        Click("Save CSV");
        await Wait("Saved CSV report.");
        if (!(await File.ReadAllTextAsync(report)).StartsWith("As of UTC,Days,Service")) throw new Exception("Invalid CSV");
        Click("Save JSON");
        await Wait("Saved JSON report.");
        if (!(await File.ReadAllTextAsync(report)).Contains("UptimePercent")) throw new Exception("Invalid availability JSON");
        Click("Save PDF");
        await Wait("Saved PDF report.");
        Click("Close");
        Click("Incidents");
        await Wait("Incident history");
        Click("Save incident report");
        await Wait("Saved incident report.");
        if (!(await File.ReadAllTextAsync(report)).Contains("Daily schedule set")) throw new Exception("Missing schedule history");
        Click("Close");
        Click("Back to Tools");
        await Wait("Domain Health");
        Find<Expander>().Single(e => e.Header is StackPanel).IsExpanded = true;
        await Wait("Sampled uptime and response time");
        Click("Customize");
        await Wait("Active incidents and latest recoveries");
    }
}
