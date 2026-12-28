using Avalonia.Controls;
using Avalonia.Threading;

namespace QuantumOps;

static class BuildProgress
{
    public static string Stage(Build build) => build.Status switch
    {
        "NEW" => "Submitted",
        "IN_QUEUE" => "Queued",
        "IN_PROGRESS" => "Building",
        "PENDING_CANCEL" => "Canceling",
        _ => build.StatusName
    };

    public static string Timing(Build build, DateTimeOffset now)
    {
        static string Elapsed(TimeSpan time) => time < TimeSpan.Zero ? "—" :
            $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
        var elapsed = "Elapsed " + Elapsed(now - build.CreatedAt);
        if (build.Status == "IN_QUEUE" && build.WaitSeconds is >= 0 and var seconds)
            return elapsed + " · Est. wait " + BuildStatistics.Duration(seconds * 1000d);
        if (build.Status == "IN_PROGRESS" && build.WorkerStarted is { } start)
            return elapsed + " · Worker " + Elapsed(now - start);
        return elapsed;
    }
}

partial class MainWindow
{
    readonly Dictionary<string, Build> trackedBuilds = [];
    DispatcherTimer? buildClock;

    void TrackBuilds(IEnumerable<Build> snapshot)
    {
        foreach (var b in snapshot.DistinctBy(b => b.Id))
            if (ActivityFeed.Running(b.Status)) trackedBuilds[b.Id] = b;
            else trackedBuilds.Remove(b.Id);
    }

    void StopBuildClock()
    {
        buildClock?.Stop();
        buildClock = null;
    }

    Control BuildCommandCenter()
    {
        var active = trackedBuilds.Values.Concat(builds.Where(b => ActivityFeed.Running(b.Status)))
            .DistinctBy(b => b.Id).OrderBy(b => b.CreatedAt).ToArray();
        var panel = Stack(false, 9, Label("Build Command Center", 19, Ink, true));
        if (api is ExpoClient)
        {
            var start = ActionButton("Start build");
            start.IsEnabled = CanChangeBuild;
            start.Click += (_, _) => StartBuild(start);
            panel.Children.Add(start);
            if (!CanChangeBuild) panel.Children.Add(Description("Build controls need an online project with verified build access and no pending action."));
        }
        if (active.Length == 0)
        {
            panel.Children.Add(EmptyCard("No builds running or queued."));
            return panel;
        }
        var waiting = active.Count(b => b.Status is "IN_QUEUE" or "NEW");
        panel.Children.Add(Description($"{waiting} waiting · {active.Count(b => b.Status == "IN_PROGRESS")} building · " +
            "Stages and wait estimates update on refresh. Includes previously loaded active builds."));
        var clocks = new List<(Build Build, TextBlock Label)>();
        foreach (var b in active)
        {
            var inspect = ActionButton("Inspect build");
            inspect.Click += (_, _) => ShowDetails(b, inspect);
            var timing = Label("", 13, Muted);
            clocks.Add((b, timing));
            var identity = Stack(false, 4, Label($"{b.PlatformName} · {b.AppVersion ?? "—"} ({b.AppBuildVersion ?? "—"})", 15, Ink, true),
                Description($"{b.BuildProfile ?? "No profile"} · {b.Id[..Math.Min(8, b.Id.Length)]}"));
            panel.Children.Add(Box(LineUp("*,Auto,Auto", identity,
                Stack(false, 4, Label(BuildProgress.Stage(b), 14, Accent, true), timing), inspect), "White", new(14), 9));
        }
        void Tick()
        {
            var now = offline ? lastRefresh ?? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow;
            foreach (var entry in clocks) entry.Label.Text = BuildProgress.Timing(entry.Build, now);
        }
        Tick();
        if (!offline)
        {
            buildClock = new() { Interval = TimeSpan.FromSeconds(1) };
            buildClock.Tick += (_, _) => Tick();
            buildClock.Start();
        }
        return panel;
    }
}
