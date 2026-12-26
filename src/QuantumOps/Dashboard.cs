using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace QuantumOps;

partial class MainWindow
{
    readonly Button dashboardRefresh = ActionButton("Refresh");
    readonly TextBlock dashboardConnection = Label("Connecting…", 13, Muted);
    readonly StackPanel dashboardBody = new() { Spacing = 22 };
    DateTimeOffset? lastRefresh;
    string dataSource = "Connecting…";
    bool offline;

    void UpdateConnection()
    {
        string when = lastRefresh is { } time ? offline ? $"   ·   Saved {time.LocalDateTime:g}" : $"   ·   Updated {time:T}" : "";
        int seconds = preferences.Value.Seconds;
        var cadence = seconds switch { 0 => "Auto off", 30 => "Every 30 sec", _ => $"Every {seconds / 60} min" };
        foreach (var label in new[] { updated, dashboardConnection })
        {
            label.Text = (ProjectDenied ? "Access denied" : offline ? "Offline · Refresh failed" : dataSource) + when + "   ·   " + cadence;
            label.Foreground = Color(offline ? "#AC3041" : Muted);
        }
    }

    Control SetupDashboard()
    {
        var panel = new DockPanel { Margin = new(30, 20, 30, 18) };
        var title = LineUp("*,Auto,Auto", Label("Dashboard", 29, Ink, true), dashboardConnection, dashboardRefresh);
        title.Margin = new(0, 0, 0, 18);
        DockPanel.SetDock(title, Dock.Top);
        dashboardRefresh.Click += async (_, _) => await Load(false);
        panel.Children.Add(title);
        panel.Children.Add(new ScrollViewer { Content = dashboardBody });
        return panel;
    }

    void DrawDashboard()
    {
        var data = DashboardSnapshot.From(builds);
        dashboardBody.Children.Clear();
        if (ProjectDenied)
        {
            dashboardBody.Children.Add(Box(Description("Expo denied access to this project. Switch projects or check your token permissions, then refresh."), "#FFECE6", new(18), 10));
            return;
        }
        if (offline)
            dashboardBody.Children.Add(Box(Label(lastRefresh == null ? "Cannot reach Expo. Try Refresh." :
                "Showing the last successful refresh. Build status may have changed.", 14, "#98362D"), "#FFECE6", new(14), 8));

        Border Metric(string title, int value, string color)
        {
            var box = Box(Stack(false, 6, Label(title, 13, Muted, true),
                Label(value.ToString(), 28, color, true)), "White", new(18, 15), 10);
            box.BorderThickness = new(0, 0, 0, 3);
            box.BorderBrush = Color(color);
            return box;
        }
        dashboardBody.Children.Add(LineUp("*,*,*,*,*", Metric("Loaded builds", data.Total, Ink),
            Metric("Finished", data.Finished, "#087253"), Metric("In progress", data.Active.Length, Accent),
            Metric("Failed", data.Failed, "#AC3041"), Metric("Downloads in queue", downloads.Jobs.Count, "#6B50AE")));

        var available = new StackPanel { Spacing = 8 };
        available.Children.Add(Label("Latest available builds", 19, Ink, true));
        available.Children.Add(Label("Newest file per environment, platform and format in the loaded builds.", 13, Muted));
        if (data.Latest.Length == 0)
            available.Children.Add(EmptyCard("No downloadable builds in this selection."));
        foreach (var build in data.Latest) available.Children.Add(DashboardRow(build, true));

        var right = new StackPanel { Spacing = 9 };
        right.Children.Add(Label("In progress", 19, Ink, true));
        if (data.Active.Length == 0) right.Children.Add(EmptyCard("No builds running or queued."));
        foreach (var build in data.Active) right.Children.Add(DashboardRow(build, false));

        var failures = Label("Recent failures", 19, Ink, true);
        failures.Margin = new(0, 10, 0, 0);
        right.Children.Add(failures);
        if (data.Errors.Length == 0) right.Children.Add(EmptyCard("No failures among the loaded builds."));
        foreach (var build in data.Errors) right.Children.Add(DashboardRow(build, false));

        var recent = Label("Latest downloads", 19, Ink, true);
        recent.Margin = new(0, 10, 0, 0);
        right.Children.Add(recent);
        var history = downloads.History.Where(r => r.Project == path).Take(3).ToList();
        if (history.Count == 0) right.Children.Add(EmptyCard("No download history for this project."));
        foreach (var item in history)
            right.Children.Add(Box(Stack(false, 4,
                Label($"{item.Platform}   {item.Version} ({item.Number})   ·   {item.FileType.ToUpperInvariant()}", 14, Ink, true),
                Label($"{item.State}   ·   {item.Finished.ToLocalTime():g}", 13, Muted)), "White", new(15), 9));
        dashboardBody.Children.Add(LineUp("1.6*,*", available, right));
    }

    static Border EmptyCard(string text) => Box(Label(text, 13, Muted), "White", new(16), 9);

    Border DashboardRow(Build b, bool available)
    {
        var details = ActionButton("Details + QR");
        details.Click += (_, _) => ShowDetails(b, details);
        var actions = Stack(true, 7, details);
        if (available)
        {
            var download = ActionButton("Download", primary: true);
            download.IsEnabled = !offline && !downloads.Active(path, b.Id);
            download.Click += async (_, _) => await Save(b);
            actions.Children.Add(download);
        }
        var title = Label($"{b.PlatformName}   {b.AppVersion ?? "—"} ({b.AppBuildVersion ?? "—"})", 15, Ink, true);
        var subtitle = Label($"{b.EnvironmentName}   ·   {b.FileType?.ToUpperInvariant() ?? b.StatusName}   ·   {b.CreatedAt.LocalDateTime:MMM d, HH:mm}", 12, Muted);
        ToolTip.SetTip(subtitle, b.BuildProfile);
        var summary = Stack(false, 6, title, subtitle);
        if (b.Remaining is { } left)
            summary.Children.Add(Label(left, 12, b.ExpiringSoon ? "#98362D" : Muted, b.ExpiringSoon));
        return Box(LineUp("*,Auto", summary, actions), "White", new(15), 9);
    }
}
