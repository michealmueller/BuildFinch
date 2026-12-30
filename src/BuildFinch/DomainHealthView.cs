using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    Control DomainHealthView(Action home)
    {
        localGuide = "Domain-Health";
        sessionLog.History.Record(DiagnosticCode.DomainOpened);
        var engine = domainChecks ?? DomainHealth.Create();
        var back = ActionButton(BackToHub);
        back.Click += (_, _) => home();
        TextBox Field(string hint, int length)
        {
            var box = new TextBox { Watermark = hint, MaxLength = length };
            AutomationProperties.SetName(box, hint);
            return box;
        }
        var target = Field("Domain or IP address", 253);
        var selector = Field("DKIM selector (optional)", 200);
        var envelope = Field("Envelope sender", 254);
        var clientIp = Field("Sending IP (IPv4 or IPv6)", 45);
        var helo = Field("HELO hostname", 253);
        var advanced = new Expander
        {
            Header = "SPF macro inputs (optional)",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Stack(false, 8,
                Description("While expanded, these values may appear in DNS queries and on screen. Use sample data. Collapse to exclude them."),
                envelope, LineUp("*,*", clientIp, helo))
        };
        var compare = new CheckBox { Content = "Compare DNS with Cloudflare and Google" };
        var dnssec = new CheckBox { Content = "Check DNSSEC with Google Public DNS" };
        var registration = new CheckBox { Content = "Check expiration via IANA directory and registry RDAP" };
        var policy = new CheckBox { Content = "Fetch the MTA-STS policy from the domain over HTTPS" };
        var external = new Expander
        {
            Header = "Optional domain lookups · collapse to clear",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Stack(false, 5, Description("Selected services receive the domain name. IANA supplies only the directory. Keep private names local. These checks skip IP addresses."),
                dnssec, registration, policy)
        };
        var run = ActionButton("Run checks", primary: true);
        var cancel = ActionButton("Cancel");
        cancel.IsVisible = false;
        var progress = LoadingStrip();
        var feedback = Description("Ready. Results stay in this view.");
        var sender = Field("Public sending IPv4 address", 15);
        var resolver = new ComboBox { ItemsSource = Enum.GetValues<Resolver>(), SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(resolver, "Reputation DNS resolver");
        Resolver SelectedResolver() => resolver.SelectedItem is Resolver choice ? choice : Resolver.Device;
        var reputation = ActionButton("Check reputation");
        var choices = Stack(false, 6);
        var disclosure = Description("");
        var findings = Stack(false, 10);
        var monitorHost = ActionButton("Add to Service Monitor");
        var handoff = Stack(false, 5, monitorHost,
            Description("Saves the HTTPS root locally and starts recurring checks. DNS and mail inputs stay here."));
        handoff.IsVisible = false;
        Uri? endpoint = null;
        monitorHost.Click += (_, _) =>
        {
            if (endpoint == null) return;
            var name = endpoint.IdnHost;
            var error = monitor.Add(name[..Math.Min(name.Length, 48)], endpoint.AbsoluteUri);
            feedback.Text = error ?? monitor.Warning ?? "Added to Service Monitor. Open Service Monitor to edit or pause.";
            if (error == null) handoff.IsVisible = false;
        };
        var summary = Stack(false, 8);
        var differences = Stack(false, 8);
        DomainFinding[]? previous = null;
        var reputationRows = Stack(false, 8);
        var copy = ActionButton("Copy report");
        var export = ActionButton("Export JSON");
        var pdf = ActionButton("Export PDF");
        var preview = new SelectableTextBlock { Foreground = Color(Ink), TextWrapping = TextWrapping.Wrap };
        var report = Stack(false, 8, new Expander { Header = "Preview redacted JSON", Content = preview,
            HorizontalAlignment = HorizontalAlignment.Stretch }, Stack(true, 10, copy, export, pdf));
        report.IsVisible = false;
        DomainFinding[] checks = [], lists = [];
        pdf.Click += async (_, _) =>
        {
            if (picking) return;
            picking = true;
            try
            {
                var bytes = AvailabilityRow.Pdf("Domain Health / redacted", DateTimeOffset.UtcNow,
                    checks.Concat(lists).Select(f => (f.Check, f.Status)));
                var path = await pickFile(new() { Title = "Save redacted PDF", SuggestedFileName = "domain-health.pdf",
                    DefaultExtension = "pdf", ShowOverwritePrompt = true });
                if (path == null) return;
                await File.WriteAllBytesAsync(path, bytes);
                feedback.Text = "Saved redacted PDF.";
            }
            catch (Exception) { feedback.Text = "Could not create PDF."; }
            finally { picking = false; }
        };
        CancellationTokenSource? active = null;

        void Draw(StackPanel panel, DomainFinding[] rows)
        {
            ShowFindings(panel, rows, feedback);
            ShowSummary(summary, [.. checks, .. lists]);
            preview.Text = DomainFinding.Report(checks.Concat(lists));
            report.IsVisible = checks.Length + lists.Length > 0;
        }

        void AddressChanged()
        {
            var ip = sender.Text?.Trim() ?? "";
            bool valid = DomainInput.PublicV4(ip);
            reputation.IsEnabled = valid && active == null;
            string via = SelectedResolver() == Resolver.Device ? "your device’s DNS resolver" : SelectedResolver().ToString();
            disclosure.Text = valid
                ? $"Check reputation sends {ip} through {via} to PSBL (spam) and DroneBL (network abuse)."
                : "Enter a public IPv4 address to enable PSBL and DroneBL checks. Private and reserved addresses are excluded.";
            Draw(reputationRows, lists = []);
        }
        AddressChanged();
        sender.TextChanging += (_, _) => AddressChanged();
        resolver.SelectionChanged += (_, _) => AddressChanged();
        void Reset()
        {
            if (active != null) return;
            previous = null;
            endpoint = null;
            handoff.IsVisible = false;
            differences.Children.Clear();
            Draw(findings, checks = []);
            choices.Children.Clear();
            sender.Text = "";
            AddressChanged();
            feedback.Text = "Ready. Results stay in this view.";
        }
        target.TextChanging += (_, _) => Reset();
        selector.TextChanging += (_, _) => Reset();
        compare.IsCheckedChanged += (_, _) => Reset();
        foreach (var option in new[] { dnssec, registration, policy })
            option.IsCheckedChanged += (_, _) => Reset();
        external.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty && !external.IsExpanded)
                dnssec.IsChecked = registration.IsChecked = policy.IsChecked = false;
        };
        foreach (var field in new[] { envelope, clientIp, helo }) field.TextChanging += (_, _) => Reset();
        advanced.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) Reset(); };
        cancel.Click += (_, _) => active?.Cancel();

        async Task Execute(bool checkLists)
        {
            if (active != null) return;
            var host = DomainInput.Host(target.Text ?? "");
            var key = selector.Text?.Trim() ?? "";
            var ip = sender.Text?.Trim() ?? "";
            if (checkLists && !DomainInput.PublicV4(ip)) return;
            if (!checkLists && (host == null || !DomainInput.Selector(host, key)))
            {
                feedback.Text = "Enter a domain or IP without a URL, port or credentials. Use a DKIM selector only with a domain.";
                return;
            }
            SpfContext? context = null;
            if (!checkLists && advanced.IsExpanded)
            {
                context = SpfContext.Parse(envelope.Text?.Trim() ?? "", clientIp.Text?.Trim() ?? "", helo.Text?.Trim() ?? "");
                if (context == null || System.Net.IPAddress.TryParse(host, out _))
                {
                    feedback.Text = "Use a domain for SPF. Check the envelope address, sending IP and HELO hostname or collapse the optional inputs.";
                    return;
                }
            }
            using var pending = new CancellationTokenSource();
            active = pending;
            Control[] inputs = [run, target, selector, compare, advanced, external, sender, resolver, reputation, choices, monitorHost];
            foreach (var input in inputs) input.IsEnabled = false;
            progress.IsVisible = cancel.IsVisible = true;
            feedback.Text = checkLists ? "Verifying blocklist access…" : "Checking DNS and HTTPS…";
            try
            {
                if (checkLists)
                {
                    Draw(reputationRows, lists = []);
                    var selected = SelectedResolver();
                    var result = await Task.Run(() => engine.Reputation(ip, selected, pending.Token), pending.Token);
                    pending.Token.ThrowIfCancellationRequested();
                    Draw(reputationRows, lists = result);
                    feedback.Text = $"Reputation results for {ip}. Each list covers different activity.";
                }
                else
                {
                    choices.Children.Clear();
                    bool compareDns = compare.IsChecked == true;
                    var options = new DomainOptions(dnssec.IsChecked == true, registration.IsChecked == true, policy.IsChecked == true);
                    var scan = await Task.Run(() => engine.Run(host!, key, compareDns, pending.Token, context, options), pending.Token);
                    pending.Token.ThrowIfCancellationRequested();
                    differences.Children.Clear();
                    if (previous != null)
                    {
                        var changes = DomainFinding.Changes(previous, scan.Findings);
                        differences.Children.Add(FindingsGroup($"Changes since last scan  ·  {changes.Length}",
                            Description(changes.Length == 0 ? "No changes detected." : string.Join("\n", changes))));
                    }
                    previous = scan.Findings;
                    if (options.Registration && DateTimeOffset.TryParse(scan.Findings.FirstOrDefault(f =>
                        f.Check == "Registration")?.Comparison, out var registrationDate))
                        registrationDates[host!] = registrationDate;
                    endpoint = new UriBuilder("https", host!).Uri;
                    handoff.IsVisible = !monitor.Options.Services.Any(s => s.Url == endpoint.AbsoluteUri);
                    Draw(findings, checks = scan.Findings);
                    foreach (var address in scan.Addresses.Take(10))
                    {
                        var choose = ActionButton($"Use {address}");
                        choose.Click += (_, _) => sender.Text = address;
                        choices.Children.Add(choose);
                    }
                    if (DomainInput.PublicV4(host!)) sender.Text = host;
                    feedback.Text = $"Results for {host}. Review unavailable checks separately.";
                }
                sessionLog.History.Record(DiagnosticCode.DomainCheck);
            }
            catch (OperationCanceledException) { feedback.Text = "Check canceled."; }
            catch (Exception)
            {
                sessionLog.History.Record(DiagnosticCode.DomainCheckFailed);
                feedback.Text = "Check failed. Verify the input and connection and retry.";
            }
            finally
            {
                active = null;
                foreach (var input in inputs) input.IsEnabled = true;
                reputation.IsEnabled = DomainInput.PublicV4(sender.Text?.Trim() ?? "");
                progress.IsVisible = cancel.IsVisible = false;
            }
        }
        run.Click += async (_, _) => await Execute(false);
        reputation.Click += async (_, _) => await Execute(true);
        copy.Click += async (_, _) =>
            feedback.Text = await CopyText(preview.Text!) ? "Redacted report copied." : "Clipboard unavailable.";
        export.Click += async (_, _) =>
        {
            if (picking) return;
            picking = true;
            var json = preview.Text!;
            try
            {
                var path = await pickFile(new()
                {
                    Title = "Export redacted report", SuggestedFileName = "domain-health.json",
                    DefaultExtension = "json", ShowOverwritePrompt = true
                });
                if (path == null) return;
                await File.WriteAllTextAsync(path, json);
                feedback.Text = "Redacted report saved.";
            }
            catch (Exception) { feedback.Text = "Could not save the report. Check the destination."; }
            finally { picking = false; }
        };
        var panel = Stack(false, 14, back, Label("Domain Health", 29, Ink, true),
            Box(Stack(false, 10, Label("DNS, mail and HTTPS", 17, Ink, true),
                Description("Query your configured DNS servers and contact the host over HTTPS. DNS records alone cannot verify a signed message."),
                LineUp("3*,2*", target, selector), advanced, external, LineUp("*,Auto", compare, run)), "#E1F7EE", new(18), 12),
            LineUp("*,Auto", feedback, cancel), progress, summary, differences, handoff,
            Box(Stack(false, 9, Label("IP reputation", 17, Ink, true),
                Description("Use the outbound mail server’s IP. A website or inbound MX host may use a different address."),
                choices, sender, LineUp("Auto,*,Auto", Label("DNS resolver", 14, Ink, true), resolver, reputation),
                disclosure, reputationRows), "White", new(18), 12),
            WatchEditor(target, selector), report, findings);
        panel.Margin = new(32);
        panel.MaxWidth = 840;
        panel.VerticalAlignment = VerticalAlignment.Top;
        var view = new ScrollViewer { Content = panel };
        view.DetachedFromVisualTree += (_, _) => active?.Cancel();
        return view;
    }
}
