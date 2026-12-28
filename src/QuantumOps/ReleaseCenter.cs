using Avalonia.Controls;

namespace QuantumOps;

record ReleaseGroup(string Version, string Environment, Build? Android, Build? Ios)
{
    public IEnumerable<Build> Platforms => new[] { Android, Ios }.OfType<Build>();
    public string State => Platforms.Any(b => b.Status is "ERRORED" or "CANCELED" ||
        b.Status == "FINISHED" && !b.Available) ? "Blocked" :
        Platforms.Any(b => b.Status != "FINISHED") ? "In progress" :
        Android == null || Ios == null ? "Incomplete" : "Ready for review";

    public static ReleaseGroup[] From(IEnumerable<Build> builds) => builds
        .Where(b => b.Platform is "IOS" or "ANDROID" && !string.IsNullOrWhiteSpace(b.AppVersion))
        .OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id, StringComparer.Ordinal)
        .GroupBy(b => (Version: b.AppVersion!.Trim(), Environment: b.EnvironmentName == "Other"
            ? "Other · " + b.BuildProfile : b.EnvironmentName))
        .Select(g => new ReleaseGroup(g.Key.Version, g.Key.Environment,
            g.FirstOrDefault(b => b.Platform == "ANDROID"), g.FirstOrDefault(b => b.Platform == "IOS")))
        .ToArray();

    public Build? Previous(Build build, ReleaseGroup[] groups) => groups
        .Where(g => g.Version != Version && g.Environment == Environment)
        .SelectMany(g => g.Platforms)
        .Where(b => b.Platform == build.Platform && b.CreatedAt < build.CreatedAt)
        .MaxBy(b => b.CreatedAt);
}

partial class MainWindow
{
    StackPanel releases = null!;
    (string Version, string Environment)? expandedRelease;

    Control ReleaseCenter()
    {
        releases = new() { Spacing = 12 };
        DrawReleases();
        return new ScrollViewer { Content = releases, Margin = new(28, 20) };
    }

    void DrawReleases()
    {
        releases.Children.Clear();
        var reload = ActionButton("Refresh");
        reload.Click += async (_, _) => await Load(false);
        var load = ActionButton("Load older");
        load.IsEnabled = hasMore && !offline;
        load.Click += async (_, _) => await Load(true);
        var automate = ActionButton("Automation");
        automate.IsEnabled = !ProjectDenied && !sessionOnly && !PrivateSession.Enabled && path.Length > 0;
        ToolTip.SetTip(automate, "Set automatic downloads and retention in a saved project profile.");
        automate.Click += (_, _) => AutomationOptions(automate);
        releases.Children.Add(LineUp("*,Auto,Auto,Auto", Label("Release Center", 27, Ink, true), automate, load, reload));
        if (ProjectDenied || access.Blocked)
        {
            releases.Children.Add(EmptyCard("Check your Expo permissions to review releases."));
            return;
        }
        releases.Children.Add(Description(offline ? "Offline · Saved build status may have changed." :
            "Latest attempt per platform and environment in loaded builds with a version. Select a version for details."));
        var groups = ReleaseGroup.From(builds);
        if (groups.Length == 0) releases.Children.Add(EmptyCard("No versioned builds loaded."));
        const string columns = "1.3*,*,*,1.2*";
        static string Status(Build? b) => b == null ? "Missing" : b.IsExpired ? "Expired" :
            b.ExpiringSoon ? "Expires soon" : b.Status == "FINISHED" && !b.Available ? "No archive" : b.StatusName;
        if (groups.Length > 0)
            releases.Children.Add(LineUp(columns, Label("Version", 13, Muted), Label("Android", 13, Muted),
                Label("iOS", 13, Muted), Label("Readiness", 13, Muted)));
        foreach (var group in groups)
        {
            var key = (group.Version, group.Environment);
            var open = expandedRelease == key;
            var select = ActionButton((open ? "− " : "+ ") + group.Version);
            select.Click += (_, _) => { expandedRelease = open ? null : key; DrawReleases(); };
            var row = LineUp(columns, Stack(false, 4, select, Label(group.Environment, 12, Muted)),
                Label(Status(group.Android), 14, Ink), Label(Status(group.Ios), 14, Ink),
                Label(group.State, 14, group.State switch
                {
                    "Ready for review" => "#087253", "Blocked" => "#AC3041", _ => Muted
                }, true));
            var card = Stack(false, 10, row);
            if (open)
            {
                var edit = ActionButton("Edit review");
                edit.Click += (_, _) => EditReview(group, edit);
                var reviews = ReadReviews();
                var review = ReleaseReview.For(group, reviews?.FirstOrDefault(r => r.Matches(group)));
                var assistant = ActionButton("Release assistant");
                assistant.IsEnabled = reviews != null;
                assistant.Click += (_, _) => ReleaseAssistant(group, review, assistant);
                card.Children.Add(LineUp("*,Auto,Auto", Description(reviews == null ? "Local review unavailable" :
                    $"QA · {review.Status} · {review.Steps.Count(s => s.Done)} of {review.Steps.Length} complete"), edit, assistant));
                card.Children.Add(Description("Build intelligence · Last 10 loaded outcomes per platform and profile through this build, compared with the previous 10. Failure changes use percentage points."));
                foreach (var build in group.Platforms)
                {
                    var comparePrior = ActionButton("Compare previous");
                    var prior = group.Previous(build, groups);
                    comparePrior.IsEnabled = prior != null;
                    comparePrior.Click += (_, _) => ShowComparison(comparePrior, build, prior);
                    card.Children.Add(LineUp("*,Auto", Description($"{build.PlatformName} · {build.BuildProfile ?? "No profile"} · {build.StatusName}"), comparePrior));
                    card.Children.Add(DashboardRow(build, build.Available));
                    card.Children.Add(Description(BuildReliability.For(build, builds).Summary()));
                }
            }
            releases.Children.Add(Box(card, "White", new(12), 10));
        }
    }
}
