using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace QuantumOps;

partial class MainWindow
{
    readonly ServiceMonitor monitor;
    internal readonly DispatcherTimer ServiceTimer = new();
    bool HasServices => monitor.Options.Services.Any(s => !s.Paused);

    void ScheduleServices()
    {
        if (ServiceTimer.IsEnabled && HasServices && ServiceTimer.Interval.TotalMinutes == monitor.Options.Minutes) return;
        ServiceTimer.Stop();
        if (!HasServices || lifetime.IsCancellationRequested) return;
        ServiceTimer.Interval = TimeSpan.FromMinutes(monitor.Options.Minutes);
        ServiceTimer.Start();
    }

    static Control ServiceTimeline(ServiceReading[] history)
    {
        var bars = new Avalonia.Controls.Primitives.UniformGrid { Columns = 60, Rows = 1, Height = 16 };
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
        var back = ActionButton("Back to Home");
        back.Click += (_, _) => home();
        var check = ActionButton("Check now");
        check.Click += async (_, _) => await monitor.CheckAll();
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
        var summary = Label("", 15, Muted, true);
        var rows = new StackPanel { Spacing = 10 };
        string? error = null, removing = null, expanded = null;
        void Draw()
        {
            var services = monitor.Options.Services;
            var active = services.Where(s => !s.Paused).ToArray();
            int Count(string state) => active.Count(s => s.Latest?.State == state);
            summary.Text = $"{Count("Healthy")} healthy     {Count("Slow")} slow     {Count("Down")} down     " +
                $"{services.Length - active.Length} paused" + (monitor.Checking ? "     Checking…" : "");
            check.IsEnabled = active.Length > 0 && !monitor.Checking;
            feedback.Text = error ?? monitor.Warning ?? configuration.Warning ?? "";
            feedback.IsVisible = feedback.Text.Length > 0;
            rows.Children.Clear();
            if (services.Length == 0)
                rows.Children.Add(Box(Stack(false, 8, Label("No services yet", 18, Ink, true),
                    Description("Add a health endpoint above. The first check runs immediately, then repeats while QuantumOps is running.")),
                    "White", new(24), 12));
            foreach (var service in services)
            {
                var last = service.Latest;
                string state = service.Paused ? "Paused" : last?.State ?? "Pending";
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
                var rename = ActionButton("Rename");
                rename.Click += (_, _) => ShowServiceRename(service, rename);
                var pause = ActionButton(service.Paused ? "Resume" : "Pause");
                pause.Click += (_, _) => { removing = null; monitor.Change(service, remove: false); };
                var remove = ActionButton("Remove");
                remove.Click += (_, _) => { removing = service.Url; Draw(); };
                var history = ActionButton(expanded == service.Url ? "Hide history" : "History");
                history.IsEnabled = last != null;
                history.Click += (_, _) => { expanded = expanded == service.Url ? null : service.Url; Draw(); };
                var body = Stack(false, 13, LineUp("Auto,*,Auto,Auto,Auto,Auto", badge, identity, history, rename, pause, remove));
                if (last != null)
                {
                    var cert = last.Expires is { } end ? $"TLS expires {end:yyyy-MM-dd}" :
                        service.Url.StartsWith("https:") ? "TLS unavailable" : "No TLS";
                    var ratio = (double)service.History.Count(r => r.Up) / service.History.Length;
                    body.Children.Add(LineUp("*,*,*,*", Label($"{last.Result} · {last.Milliseconds} ms", 13, Ink, true),
                        Label($"{ratio:P1} OK · {service.History.Length} {(service.History.Length == 1 ? "check" : "checks")}", 13, Muted),
                        Label(cert, 13, last.Expiring ? "#AC3041" : Muted), Label($"Last check {last.At.LocalDateTime:g}", 13, Muted)));
                    body.Children.Add(ServiceTimeline(service.History));
                    if (expanded == service.Url)
                    {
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
            error = monitor.Add(name.Text ?? "", url.Text ?? "");
            if (error == null)
            {
                name.Clear();
                url.Clear();
            }
            Draw();
        };
        var heading = LineUp("*,Auto,Auto", Label("Service Monitor", 29, Ink, true), interval, check);
        var intro = Box(Stack(false, 10, LineUp("2*,4*,Auto", name, url, add),
            Description("Use a read-only health URL without secrets. Names, URLs and the last 60 checks are saved on this device."),
            feedback), "White", new(18), 12);
        var panel = Stack(false, 18, back, heading, intro,
            LineUp("*,Auto,Auto", summary, alerts, background), rows,
            Description("HTTP 2xx is healthy. Responses taking at least 1 second are slow. Alerts cover failures, recovery and certificates expiring within 14 days."));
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
        view.AttachedToVisualTree += (_, _) => { monitor.Changed += Refresh; Draw(); };
        view.DetachedFromVisualTree += (_, _) => monitor.Changed -= Refresh;
        return view;
    }
}
