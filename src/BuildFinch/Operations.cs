using Avalonia.Controls;
using Avalonia.Layout;

namespace BuildFinch;

record DashboardOptions(bool Incidents = true, bool Expirations = true, bool Failures = true, bool Trends = true);

static class Operations
{
    public static string Status(MonitoredService[] services)
    {
        var active = services.Where(s => !s.Paused).ToArray();
        if (active.Length == 0) return "No active services";
        return $"{active.Count(s => s.State == "Healthy")} healthy · {active.Count(s => s.State == "Slow")} slow · " +
            $"{active.Count(s => s.State == "Down")} down · {active.Count(s => s.Latest == null)} pending";
    }

    public static IEnumerable<string> Events(MonitoredService service)
    {
        if (service.Outage is { } outage)
            yield return $"{service.Name} · {(service.Paused ? "Paused during outage" : "Down")} since {outage.FirstFailure.LocalDateTime:g}";
        var history = service.History;
        for (int i = history.Length - 1; i > 0; i--)
            if (history[i].Up && !history[i - 1].Up)
            {
                yield return $"{service.Name} · Recovered {history[i].At.LocalDateTime:g}";
                break;
            }
    }
}

partial class MainWindow
{
    readonly Dictionary<string, DateTimeOffset> registrationDates = new();
    (Control Panel, Action Refresh) OperationsPanel(Tool[] tools)
    {
        var file = new LocalFile<DashboardOptions>(configuration.Folder, "dashboard.json");
        var options = file.Read() ?? new();
        var summary = Label("", 14, Ink, true);
        var body = Stack(false, 10);
        var configure = ActionButton("Customize");
        var controls = Stack(false, 3);
        controls.IsVisible = false;
        configure.Click += (_, _) => controls.IsVisible = !controls.IsVisible;
        var warning = Description(file.Warning ?? "");
        void Toggle(string title, bool enabled, Func<bool, DashboardOptions> change)
        {
            var box = new CheckBox { Content = title, IsChecked = enabled };
            box.IsCheckedChanged += (_, _) =>
            {
                options = change(box.IsChecked == true);
                file.Save(options);
                warning.Text = file.Warning ?? "";
                Draw();
            };
            controls.Children.Add(box);
        }
        var shortcuts = Stack(true, 6);
        var panel = new Expander
        {
            Header = Stack(false, 4, Label("Operations dashboard", 16, Ink, true), summary),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Stack(false, 8, LineUp("*,Auto", shortcuts, configure), controls, warning, body)
        };
        string? selected = null;
        Toggle("Incidents", options.Incidents, b => options with { Incidents = b });
        Toggle("Expirations", options.Expirations, b => options with { Expirations = b });
        Toggle("Build and download failures", options.Failures, b => options with { Failures = b });
        Toggle("Service charts", options.Trends, b => options with { Trends = b });
        void Draw()
        {
            var services = monitor.Options.Services;
            summary.Text = Operations.Status(services);
            if (!panel.IsExpanded) return;
            shortcuts.Children.Clear();
            foreach (var tool in tools.Where(t => (configuration.Value.PinnedTools ?? []).Contains(t.Id)).Take(2))
            {
                var go = ActionButton(tool.Name);
                go.Click += (_, _) => tool.Open();
                shortcuts.Children.Add(go);
            }
            body.Children.Clear();
            void Widget(string heading, IEnumerable<string> items, string empty)
            {
                var lines = items.ToArray();
                body.Children.Add(Box(Stack(false, 5, Label(heading, 15, Ink, true),
                    Description(lines.Length == 0 ? empty : string.Join("\n", lines))), "White", new(14), 10));
            }
            if (options.Incidents) Widget("Active incidents and latest recoveries", services.SelectMany(Operations.Events),
                "No outages or recoveries in recent samples.");
            if (options.Expirations)
            {
                var cutoff = DateTimeOffset.UtcNow.AddDays(60);
                Widget("Expirations · next 60 days and overdue", services.Where(s => s.Latest?.Expires <= cutoff)
                    .OrderBy(s => s.Latest!.Expires).Select(s => $"{s.Name} · TLS {s.Latest!.Expires:yyyy-MM-dd}")
                    .Concat(registrationDates.Where(d => d.Value <= cutoff).Select(d => $"{d.Key} · registration {d.Value:yyyy-MM-dd}"))
                    .Concat(watches.Items.SelectMany(w => new[] {
                        w.History.FirstOrDefault()?.Certificate is { } c && c <= cutoff ? $"{w.Host} · TLS {c:yyyy-MM-dd}" : null,
                        w.History.FirstOrDefault()?.Registration is { } r && r <= cutoff ? $"{w.Host} · registration {r:yyyy-MM-dd}" : null
                    }).OfType<string>()).Distinct(),
                    "No upcoming dates in checked services.");
            }
            if (options.Failures)
            {
                var failures = builds.Where(b => b.Status == "ERRORED").Select(b => (At: b.CreatedAt, Text: $"{b.Platform} build"))
                    .Concat(downloads.History.Where(d => d.State == DownloadState.Failed).Select(d => (At: d.Finished, Text: $"{d.Platform} download")));
                Widget("Recent failures · loaded builds and download history", failures.OrderByDescending(f => f.At)
                    .Take(5).Select(f => $"{f.Text} · {f.At.LocalDateTime:g}"), "No failures in available data.");
            }
            if (options.Trends && services.Length > 0)
            {
                int index = Math.Max(0, Array.FindIndex(services, s => s.Url == selected));
                var picker = new ComboBox { ItemsSource = services.Select(s => s.Name).ToArray(), SelectedIndex = index };
                Avalonia.Automation.AutomationProperties.SetName(picker, "Dashboard service");
                var chart = Stack(false, 8);
                void Plot()
                {
                    if (picker.SelectedIndex < 0) return;
                    var item = services[picker.SelectedIndex];
                    selected = item.Url;
                    chart.Children.Clear();
                    if (item.History.Length > 0) chart.Children.Add(ServiceTimeline(item.History));
                    chart.Children.Add(PeriodSummary(item.Hours));
                }
                picker.SelectionChanged += (_, _) => Plot();
                Plot();
                body.Children.Add(LineUp("*,Auto", Label("Sampled uptime and response time", 15, Ink, true), picker));
                body.Children.Add(chart);
            }
        }
        panel.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) Draw(); };
        Draw();
        bool queued = false;
        void Refresh()
        {
            if (queued) return;
            queued = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                queued = false;
                if (panel.IsLoaded) Draw();
            }, Avalonia.Threading.DispatcherPriority.Background);
        }
        return (panel, Refresh);
    }
}
