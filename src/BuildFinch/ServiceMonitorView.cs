using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace BuildFinch;

partial class MainWindow
{
    readonly ServiceMonitor monitor;
    internal readonly DispatcherTimer PruneTimer = new() { Interval = TimeSpan.FromHours(1) };
    internal readonly DispatcherTimer ServiceTimer = new();
    long nextCheck;
    void ScheduleNextCheck() => nextCheck = Environment.TickCount64 + (long)ServiceTimer.Interval.TotalMilliseconds;
    bool HasServices => monitor.Options.Services.Any(s => !s.Paused);

    void ScheduleServices()
    {
        if (ServiceTimer.IsEnabled && HasServices && ServiceTimer.Interval.TotalMinutes == monitor.Options.Minutes) return;
        ServiceTimer.Stop();
        if (!HasServices || lifetime.IsCancellationRequested) return;
        ServiceTimer.Interval = TimeSpan.FromMinutes(monitor.Options.Minutes);
        ScheduleNextCheck();
        ServiceTimer.Start();
    }

    static Control ServiceTimeline(ServiceReading[] history)
    {
        var bars = new Avalonia.Controls.Primitives.UniformGrid
            { Columns = 60, Rows = 1, Height = 16, UseLayoutRounding = false, ClipToBounds = true };
        for (int i = history.Length; i < 60; i++)
            bars.Children.Add(new Border { Background = Color("#EFF2F6"), CornerRadius = new(2), Margin = new(1, 0) });
        foreach (var sample in history)
        {
            var bar = new Border
            {
                Background = Color(!sample.Up ? "#AC3041" : sample.Slow ? "#D48900" : "#087253"),
                CornerRadius = new(2), Margin = new(1, 0)
            };
            ToolTip.SetTip(bar, $"{sample.At.LocalDateTime:G} · {sample.State} · {sample.Result} · {sample.Milliseconds} ms");
            bars.Children.Add(bar);
        }
        return bars;
    }

    static Control ResponseTrend(ServiceReading[] history)
    {
        var peak = Math.Max(1, history.Where(r => r.Status != null).Select(r => r.Milliseconds).DefaultIfEmpty().Max());
        var chart = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1, Columns = history.Length, Height = 58 };
        foreach (var reading in history)
        {
            var bar = new Border
            {
                Background = Color(!reading.Up ? "#AC3041" : reading.Slow ? "#D48900" : "#087253"),
                Height = reading.Status == null ? 3 : Math.Clamp(54d * reading.Milliseconds / peak, 4, 54),
                MaxWidth = 34, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new(1, 0), CornerRadius = new(2)
            };
            ToolTip.SetTip(bar, $"{reading.At.LocalDateTime:G} · {reading.Result} · {reading.Milliseconds} ms");
            chart.Children.Add(bar);
        }
        return Box(Stack(false, 6, LineUp("*,Auto", Label("HTTP response time", 13, Ink, true),
            Label($"Peak {peak:N0} ms · latest on right", 12, Muted)), chart), "#F8FAFD", new(12), 8);
    }

    void ShowServiceRename(MonitoredService service, Button from)
    {
        var input = new TextBox { Text = service.Name, MaxLength = 48 };
        AutomationProperties.SetName(input, "New service name");
        var warning = Description("");
        warning.Foreground = Color("#AC3041");
        warning.IsVisible = false;
        var cancel = ActionButton("Cancel");
        var save = ActionButton("Save name", primary: true);
        save.IsDefault = true;
        cancel.Click += (_, _) => HideDetails();
        save.Click += (_, _) =>
        {
            if (monitor.Rename(service, input.Text ?? "") is { } error)
            {
                warning.Text = error;
                warning.IsVisible = true;
                input.Focus();
                return;
            }
            HideDetails();
        };
        var endpoint = Label(service.Url, 13, Muted);
        ToolTip.SetTip(endpoint, service.Url);
        var actions = Stack(true, 10, cancel, save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        ShowOverlay(Stack(false, 12, Label("Rename service", 22, Ink, true), endpoint,
            Label("Service name", 14, Ink, true), input, warning, actions), cancel, from, 480);
        input.Focus();
        input.SelectAll();
    }

    Control ServiceMonitorView(Action home)
    {
        localGuide = "Service-Monitor";
        sessionLog.History.Record(DiagnosticCode.MonitorOpened);
        var countdown = Label("", 13, Muted);
        ToolTip.SetTip(countdown, "Time until the next scheduled check of all active services.");
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var mute = ActionButton("Mute for 1 hour");
        var muted = Label("", 13, Muted);
        var incidents = new List<(TextBlock Label, ServiceOutage Outage)>();
        void UpdateClock()
        {
            mute.IsEnabled = monitor.ManualMute || monitor.Options.Alerts && !monitor.ScheduledMute;
            muted.IsVisible = monitor.Muted || monitor.Options.Maintenance != null;
            muted.Text = monitor.ManualMute ? $"Muted until {monitor.MutedUntil?.LocalDateTime:t}" :
                monitor.Options.Maintenance is { } m ? $"{(monitor.ScheduledMute ? "Muted" : "Daily")} {m.Start:HH:mm} – {m.End:HH:mm}" : "";
            if (mute.Content is TextBlock text) text.Text = monitor.ManualMute ? "Unmute" : "Mute for 1 hour";
            foreach (var (label, outage) in incidents)
            {
                var elapsed = DateTimeOffset.UtcNow - outage.FirstFailure;
                label.Text = $"{(elapsed.TotalMinutes < 1 ? "<1" : Math.Floor(elapsed.TotalMinutes).ToString("N0"))} min since first failure";
            }
            countdown.IsVisible = ServiceTimer.IsEnabled && HasServices;
            var seconds = Math.Max(0, (nextCheck - Environment.TickCount64 + 999) / 1000);
            countdown.Text = $"Next check in {seconds / 60}:{seconds % 60:00}";
        }
        clock.Tick += (_, _) => UpdateClock();
        var back = ActionButton(BackToHub);
        back.Click += (_, _) => home();
        var check = ActionButton("Check now");
        check.Click += async (_, _) => await monitor.CheckAll();
        var failed = ActionButton("Check failed services");
        failed.Click += async (_, _) => await monitor.CheckFailed();
        ToolTip.SetTip(failed, "Check all down services, including those hidden by filters.");
        mute.Click += (_, _) => { monitor.SetMaintenance(!monitor.ManualMute); UpdateClock(); };
        var maintenance = ActionButton("Maintenance");
        maintenance.Click += (_, _) => MaintenanceSettings(maintenance);
        ToolTip.SetTip(mute, "Silence all service alerts for an hour or until you quit. Checks continue.");
        var progress = LoadingStrip();
        var connection = Description("");
        connection.Foreground = Color("#98362D");
        var interval = Filter(133, "Every minute", "Every 5 min", "Every 15 min");
        AutomationProperties.SetName(interval, "Check interval");
        int[] minutes = [1, 5, 15];
        interval.SelectedIndex = Array.IndexOf(minutes, monitor.Options.Minutes);
        var alerts = new CheckBox { Content = "Desktop alerts", IsChecked = monitor.Options.Alerts };
        var background = new CheckBox { Content = "Keep running on close", IsChecked = configuration.Value.CloseToTray };
        var name = new TextBox { Watermark = "Service name", MaxLength = 48 };
        var url = new TextBox { Watermark = "https://example.com/health", MaxLength = 512 };
        AutomationProperties.SetName(name, "Service name");
        AutomationProperties.SetName(url, "Service URL");
        var add = ActionButton("Add service", primary: true);
        var feedback = Description("");
        feedback.Foreground = Color("#AC3041");
        var fields = new ServiceFields(new(), compact: false);
        var advanced = new Expander
        {
            Header = "Group and check settings", Content = fields.Form,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var healthy = Label("", 15, "#087253", true);
        var slow = Label("", 15, "#98362D", true);
        var down = Label("", 15, "#AC3041", true);
        var paused = Label("", 15, Muted, true);
        var totals = LineUp("*,*,*,*", Box(healthy, "#E1F7EE", new(16, 10), 10),
            Box(slow, "#FFECE6", new(16, 10), 10), Box(down, "#FFECEF", new(16, 10), 10),
            Box(paused, "#EFF2F6", new(16, 10), 10));
        var summary = Label("", 14, Muted, true);
        var rows = new StackPanel { Spacing = 10 };
        string? error = null, removing = null, expanded = null;
        var filters = new ServiceFilters();
        filters.Changed += Draw;
        void Draw()
        {
            incidents.Clear();
            var services = monitor.Options.Services;
            var visible = filters.Apply(services);
            int Count(string state) => services.Count(s => s.State == state);
            healthy.Text = $"{Count("Healthy")} healthy";
            slow.Text = $"{Count("Slow")} slow";
            down.Text = $"{Count("Down")} down";
            paused.Text = $"{Count("Paused")} paused";
            summary.Text = $"Showing {visible.Length} of {services.Length} {(services.Length == 1 ? "service" : "services")}" +
                (Count("Pending") > 0 ? $" · {Count("Pending")} pending" : "") + (monitor.Checking ? " · Checking…" : "");
            failed.IsEnabled = !monitor.Checking && Count("Down") > 0;
            progress.IsVisible = monitor.Checking;
            var recentFailures = services.Where(s => !s.Paused && s.Latest is
                { Result: "DNS failure" or "Connection failed" or "Timeout" } sample &&
                sample.At >= DateTimeOffset.UtcNow.AddMinutes(-monitor.Options.Minutes)).ToArray();
            connection.IsVisible = recentFailures.Select(s => new Uri(s.Url).IdnHost).Distinct().Count() > 1;
            connection.Text = "Multiple hosts unreachable. Check your network or VPN before assuming a service outage.";
            check.IsEnabled = HasServices && !monitor.Checking;
            if (check.Content is TextBlock caption) caption.Text = monitor.Checking ? "Checking…" : "Check now";
            totals.IsVisible = filters.Bar.IsVisible = services.Length > 0;
            feedback.Text = error ?? monitor.Warning ?? configuration.Warning ?? "";
            feedback.IsVisible = feedback.Text.Length > 0;
            rows.Children.Clear();
            if (services.Length == 0)
                rows.Children.Add(Box(Stack(false, 8, Label("No services yet", 18, Ink, true),
                    Description("Add a health endpoint above. The first check runs immediately, then repeats while BuildFinch is running.")),
                    "White", new(24), 12));
            else if (visible.Length == 0)
                rows.Children.Add(Description("No services match. Clear filters to see all services."));
            foreach (var group in visible.GroupBy(s => s.GroupName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var active = group.Count(s => !s.Paused);
                var health = active == 0 ? "All paused" : $"{group.Count(s => s.State == "Healthy")} healthy · {active} active";
                rows.Children.Add(LineUp("*,Auto", Label(group.Key, 16, Ink, true), Label(health, 13, Muted)));
                foreach (var service in group) DrawService(service);
            }
            UpdateClock();
        }

        void DrawService(MonitoredService service)
        {
            var last = service.Latest;
            string state = service.State;
            var (ink, fill) = state switch
            {
                "Healthy" => ("#087253", "#E1F7EE"),
                "Down" => ("#AC3041", "#FFECEF"),
                "Slow" => ("#98362D", "#FFECE6"),
                _ => (Muted, "#EFF2F6")
            };
            var badge = Box(Label(state, 13, ink, true), fill, new(10, 5), 12);
            badge.VerticalAlignment = VerticalAlignment.Center;
            var identity = Stack(false, 4, Label(service.Name, 16, Ink, true), Label(service.Url, 13, Muted));
            ToolTip.SetTip(identity, service.Url);
            var checking = monitor.IsChecking(service.Url);
            var single = ActionButton(checking ? "Checking…" : "Check");
            single.IsEnabled = !service.Paused && !checking;
            AutomationProperties.SetName(single, $"Check {service.Name}");
            single.Click += async (_, _) => await monitor.CheckOne(service.Url);
            var settings = ActionButton("Check settings");
            settings.Click += (_, _) => ShowServiceRules(service, settings);
            var rename = ActionButton("Rename");
            rename.Click += (_, _) => ShowServiceRename(service, rename);
            var pause = ActionButton(service.Paused ? "Resume" : "Pause");
            pause.Click += (_, _) => { removing = null; monitor.Change(service, remove: false); };
            var remove = ActionButton("Remove");
            remove.Click += (_, _) => { removing = service.Url; Draw(); };
            var history = ActionButton(expanded == service.Url ? "Hide history" : "History");
            history.IsEnabled = last != null;
            history.Click += (_, _) => { expanded = expanded == service.Url ? null : service.Url; Draw(); };
            var body = Stack(false, 13, LineUp("Auto,*,Auto,Auto,Auto,Auto,Auto,Auto",
                badge, identity, single, history, settings, rename, pause, remove));
            if (last != null)
            {
                var cert = last.Expires is { } end ? $"TLS expires {end:yyyy-MM-dd}" :
                    service.Url.StartsWith("https:") ? "TLS unavailable" : "No TLS";
                var ratio = (double)service.History.Count(r => r.Up) / service.History.Length;
                var responses = service.History.Where(r => r.Status.HasValue).ToArray();
                var average = responses.Length == 0 ? "No HTTP response" : $"Avg {responses.Average(r => r.Milliseconds):N0} ms";
                var metrics = LineUp("*,*,*,*,1.3*", Label($"{last.Result} · {last.Milliseconds} ms", 13, Ink, true),
                    Label($"{ratio:P1} uptime", 13, Muted, true), Label(average, 13, Muted),
                    Label(cert, 13, last.NearExpiry(service.Rules.CertificateDays) ? "#AC3041" : Muted), Label($"Last check {last.At.LocalDateTime:g}", 13, Muted));
                ToolTip.SetTip(metrics, $"Uptime is the share of successful checks in the last {service.History.Length} samples. Average includes HTTP responses only.");
                body.Children.Add(metrics);
                if (service.Outage is { } outage)
                {
                    var duration = Label("", 13, "#AC3041", true);
                    incidents.Add((duration, outage));
                    string success = (outage.LastSuccess ?? service.History.LastOrDefault(s => s.Up)?.At) is { } ok
                        ? $"Last success {ok.LocalDateTime:g}" : "No success in recent history";
                    body.Children.Add(LineUp("*,Auto", duration, Label(success, 13, Muted)));
                }
                var count = service.History.Length;
                body.Children.Add(LineUp("Auto,*", Label($"{count} {(count == 1 ? "check" : "checks")}", 12, Muted),
                    ServiceTimeline(service.History)));
                if (expanded == service.Url)
                {
                    body.Children.Add(PeriodSummary(service.Hours));
                    if (responses.Length > 0) body.Children.Add(ResponseTrend(service.History));
                    var readings = new StackPanel { Spacing = 6 };
                    foreach (var sample in service.History.Reverse())
                        readings.Children.Add(LineUp("2*,*,*,*", Label(sample.At.LocalDateTime.ToString("G"), 13, Muted),
                            Label(sample.State, 13, sample.Up ? Ink : "#AC3041"), Label(sample.Result, 13), Label($"{sample.Milliseconds} ms", 13)));
                    body.Children.Add(new ScrollViewer { Content = readings, MaxHeight = 180 });
                }
            }
            if (removing == service.Url)
            {
                var confirm = ActionButton("Confirm removal");
                confirm.Click += (_, _) => { removing = null; monitor.Change(service, remove: true); };
                var cancel = ActionButton("Cancel");
                cancel.Click += (_, _) => { removing = null; Draw(); };
                body.Children.Add(LineUp("*,Auto,Auto", Label("Remove this service and its local history?"), cancel, confirm));
            }
            rows.Children.Add(Box(body, "White", new(20, 16), 12));
        }

        void Configure()
        {
            if (interval.SelectedIndex < 0) return;
            monitor.Configure(minutes[interval.SelectedIndex], alerts.IsChecked == true);
        }
        interval.SelectionChanged += (_, _) => Configure();
        alerts.IsCheckedChanged += (_, _) => Configure();
        background.IsCheckedChanged += (_, _) =>
        {
            configuration.Save(configuration.Value with { CloseToTray = background.IsChecked == true });
            UpdateBackgroundInfo();
            Draw();
        };
        add.Click += (_, _) =>
        {
            var rules = fields.Read();
            error = monitor.Add(name.Text ?? "", url.Text ?? "", rules);
            if (rules.Validate() != null) advanced.IsExpanded = true;
            if (error == null)
            {
                name.Clear();
                url.Clear();
                fields.Set(new());
                advanced.IsExpanded = false;
            }
            Draw();
        };
        var heading = LineUp("*,Auto,Auto,Auto", Label("Service Monitor", 29, Ink, true), countdown, interval, check);
        ToolTip.SetTip(check, "Check all active services, including those hidden by filters.");
        var intro = Box(Stack(false, 10, LineUp("2*,4*,Auto", name, url, add), advanced,
            Description("Use a read-only URL without secrets. This device saves names, URLs, 60 checks and up to 30 days of hourly totals."),
            feedback), "White", new(18), 12);
        var incidentButton = ActionButton("Incidents");
        incidentButton.Click += (_, _) => IncidentHistory(incidentButton);
        var reports = ActionButton("Reports");
        reports.Click += (_, _) => AvailabilityReport(reports);
        var panel = Stack(false, 14, LineUp("*,Auto,Auto", back, incidentButton, reports), heading, totals, intro, filters.Bar,
            LineUp("*,Auto,Auto", summary, alerts, background),
            LineUp("Auto,*,Auto,Auto", failed, muted, maintenance, mute), progress, connection, rows,
            Description("HTTP 2xx counts as success. Choose certificate warning days in Check settings. Maintenance silences alerts while checks continue."));
        panel.Margin = new(32);
        panel.MaxWidth = 1100;
        panel.VerticalAlignment = VerticalAlignment.Top;
        var view = new ScrollViewer { Content = panel };
        // Coalesce near-simultaneous results into one render per dispatcher turn.
        bool queued = false;
        void Refresh()
        {
            if (queued) return;
            queued = true;
            Dispatcher.UIThread.Post(() =>
            {
                queued = false;
                if (view.IsLoaded) Draw();
            }, DispatcherPriority.Background);
        }
        view.AttachedToVisualTree += (_, _) => { monitor.Changed += Refresh; Draw(); clock.Start(); };
        view.DetachedFromVisualTree += (_, _) => { clock.Stop(); monitor.Changed -= Refresh; };
        return view;
    }
}
