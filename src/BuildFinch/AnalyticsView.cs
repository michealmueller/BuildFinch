using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static BuildFinch.BuildStatistics;

namespace BuildFinch;

partial class MainWindow
{
    static readonly int[] Periods = [7, 30, 90];
    readonly ComboBox period = Filter(148, "Last 7 days", "Last 30 days", "Last 90 days");
    readonly ComboBox analyticsPlatform = Filter(148, "All platforms", "Android", "iOS");
    readonly ComboBox analyticsEnvironment = Filter(180, ["All environments", .. AlertSettings.Environments]);
    readonly ComboBox measure = Filter(150, "Outcomes", "Failure rate", "Build time");
    readonly Button analyticsRefresh = ActionButton("Refresh");
    readonly Button extendHistory = ActionButton("Load more history");
    readonly TextBlock coverage = Label("", 13, Muted);
    readonly StackPanel analyticsBody = new() { Spacing = 16 };
    readonly ScrollViewer analyticsScroll = new();
    AnalyticsHistory? analyticsHistory;
    CancellationTokenSource? readingHistory;
    string? historyFailure;
    int failureLimit = 6;
    int Days => Periods[Math.Max(0, period.SelectedIndex)];
    DateTimeOffset AsOf => lastRefresh ?? DateTimeOffset.Now;
    DateOnly ComparisonStart => DateOnly.FromDateTime(AsOf.LocalDateTime).AddDays(1 - 2 * Days);

    Control SetupAnalytics()
    {
        period.SelectedIndex = 1;
        AutomationProperties.SetName(period, "Analytics period");
        AutomationProperties.SetName(analyticsPlatform, "Analytics platform");
        AutomationProperties.SetName(analyticsEnvironment, "Analytics environment");
        AutomationProperties.SetName(measure, "Chart metric");
        var heading = LineUp("*,Auto,Auto,Auto,Auto,Auto", Label("Analytics", 29, Ink, true),
            period, analyticsPlatform, analyticsEnvironment, measure, analyticsRefresh);
        var statusRow = LineUp("*,Auto", coverage, extendHistory);
        statusRow.MinHeight = 36;
        var header = Stack(false, 8, heading, statusRow);
        header.Margin = new(0, 0, 0, 10);
        DockPanel.SetDock(header, Dock.Top);
        analyticsScroll.Content = analyticsBody;
        void FilterChanged()
        {
            if (current != Section.Analytics) return;
            failureLimit = 6;
            analyticsScroll.Offset = default;
            DrawAnalytics();
        }
        period.SelectionChanged += (_, _) =>
        {
            if (current != Section.Analytics) return;
            failureLimit = 6;
            analyticsScroll.Offset = default;
            RefreshAnalytics();
        };
        analyticsPlatform.SelectionChanged += (_, _) => FilterChanged();
        analyticsEnvironment.SelectionChanged += (_, _) => FilterChanged();
        measure.SelectionChanged += (_, _) => FilterChanged();
        analyticsRefresh.Click += async (_, _) => await Load(false);
        extendHistory.Click += (_, _) => RefreshAnalytics();
        return new DockPanel { Margin = new(30, 20, 30, 18), Children = { header, analyticsScroll } };
    }

    void CancelAnalytics()
    {
        readingHistory?.Cancel();
        readingHistory = null;
    }

    void ResetAnalytics()
    {
        CancelAnalytics();
        analyticsHistory = null;
        analyticsBody.Children.Clear();
        analyticsPlatform.SelectedIndex = analyticsEnvironment.SelectedIndex = measure.SelectedIndex = 0;
        period.SelectedIndex = 1;
        failureLimit = 6;
        analyticsScroll.Offset = default;
    }

    void RefreshAnalytics()
    {
        CancelAnalytics();
        historyFailure = null;
        if (!busy && !offline && analyticsHistory is { } history && !history.Covers(ComparisonStart))
        {
            readingHistory = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = ReadHistory(history, path, readingHistory);
        }
        DrawAnalytics();
    }

    async Task ReadHistory(AnalyticsHistory history, string source, CancellationTokenSource request)
    {
        try
        {
            var result = await history.Extend(api, source, ComparisonStart, request.Token);
            if (!request.IsCancellationRequested && source == path) analyticsHistory = result;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested) sessionLog.History.Record(DiagnosticCode.AnalyticsFailed);
            if (!request.IsCancellationRequested)
                historyFailure = ExpoFailure.Denied(error) ? "Older history access denied · Partial history" :
                    ExpoFailure.Network(error) ? "Connection lost · Partial history" : "Could not load older results · Partial history";
        }
        finally
        {
            if (readingHistory == request)
            {
                readingHistory = null;
                if (current == Section.Analytics && !request.IsCancellationRequested) DrawAnalytics();
            }
            request.Dispose();
        }
    }

    void DrawAnalytics()
    {
        analyticsBody.Children.Clear();
        var history = analyticsHistory;
        var complete = history?.Covers(ComparisonStart) == true && !offline;
        extendHistory.IsVisible = !complete && history != null && !offline && readingHistory == null;
        extendHistory.IsEnabled = !busy;
        if (history == null)
        {
            coverage.Text = offline ? "Offline · Refresh to reconnect." : "Loading project history…";
            return;
        }
        var snapshot = AnalyticsSnapshot.Create(history.Rows, AsOf, Days,
            analyticsPlatform.SelectedIndex > 0 ? analyticsPlatform.SelectedItem as string : null,
            analyticsEnvironment.SelectedIndex > 0 ? analyticsEnvironment.SelectedItem as string : null, complete);
        var scope = offline ? "Offline · Saved results only" : historyFailure != null ? historyFailure :
            readingHistory != null ? "Loading history…" : !history.Covers(snapshot.Start) ? "Partial history" :
            !complete ? "Partial comparison period" : $"Compared with prior {Days} days";
        coverage.Text = $"{snapshot.Start:MMM d, yyyy} – {snapshot.End:MMM d, yyyy}   ·   {scope}   ·   {history.Rows.Length} builds reviewed";
        coverage.Foreground = Color(offline || historyFailure != null || !complete && readingHistory == null ? "#98362D" : Muted);
        ToolTip.SetTip(coverage, $"Local creation dates through {AsOf.LocalDateTime:g}. Comparisons require both periods.");
        var stats = snapshot.Current;
        if (stats.Total == 0)
        {
            analyticsBody.Children.Add(EmptyCard(readingHistory != null ? "Checking earlier pages…" :
                "No builds match this period and filters. Try a longer period or another platform."));
            return;
        }

        Border Card(string name, string value, string caption, string color, string help)
        {
            var card = Box(Stack(false, 6, Label(name, 13, Muted, true), Label(value, 27, color, true),
                Label(caption, 12, Muted)), "White", new(16, 13), 10);
            ToolTip.SetTip(card, help);
            return card;
        }
        string failureChange = snapshot.Previous?.FailureRate is double prior && stats.FailureRate is double rate
            ? $"{rate - prior:+0.#;-0.#;0} pp vs prior {Days} days" : $"{stats.Failed} failed";
        var buildChange = snapshot.Previous?.MedianMs is double previous && stats.MedianMs is double median
            ? $"Prior median  {Duration(previous)}" : $"{stats.Timed} timed builds";
        analyticsBody.Children.Add(LineUp("*,*,*,*,*",
            Card("Builds", stats.Total.ToString(), $"{stats.Running} active · {stats.Canceled} canceled", Ink,
                "Includes every status, grouped by creation date."),
            Card("Success rate", Rate(stats.SuccessRate), $"{stats.Succeeded} of {stats.Decided} succeeded", "#087253",
                "Finished divided by finished plus failed. Canceled and active builds are excluded."),
            Card("Failure rate", Rate(stats.FailureRate), failureChange, stats.Failed > 0 ? "#AC3041" : Ink,
                "Failed divided by finished plus failed. Change is in percentage points."),
            Card("Median build", Duration(stats.MedianMs), buildChange, Accent,
                "Middle build duration reported by Expo for successful builds, excluding queue time."),
            Card("Average queue", Duration(stats.MeanQueueMs), $"{stats.Queued} queue samples", "#6B50AE",
                "Average Expo queue time for successful builds with timing data.")));

        analyticsBody.Children.Add(LineUp("2*,*", TrendChart(snapshot), PerformanceCard(stats)));
        analyticsBody.Children.Add(ProfileTable(snapshot));
        analyticsBody.Children.Add(FailureList(snapshot));
    }

    static Border PerformanceCard(BuildStatistics stats)
    {
        Control Timing(string name, double? ms) => LineUp("*,Auto", Label(name, 14), Label(Duration(ms), 15, Ink, true));
        var help = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Color(Muted),
            Text = $"Successful build samples · {stats.Timed} build time, {stats.Queued} queue, {stats.ElapsedSamples} end to end. P90 is the 90th percentile." };
        return Box(new StackPanel { Spacing = 14, Children =
        {
            Label("Performance", 18, Ink, true),
            Timing("Median build time", stats.MedianMs),
            Timing("P90 build time", stats.P90Ms),
            Timing("Average queue", stats.MeanQueueMs),
            Timing("Average end to end", stats.MeanElapsedMs),
            help
        } }, "White", new(18), 10);
    }

    static Border ProfileTable(AnalyticsSnapshot snapshot)
    {
        const string widths = "2*,0.7*,0.7*,0.9*,0.9*,0.9*,1*";
        var table = new StackPanel { Spacing = 11 };
        table.Children.Add(Label("Performance by profile", 18, Ink, true));
        TextBlock Head(string text) => Label(text, 12, Muted, true);
        table.Children.Add(LineUp(widths, Head("PLATFORM / PROFILE"), Head("BUILDS"), Head("FAILED"),
            Head("FAILURE RATE"), Head("MEDIAN"), Head("P90"), Head("AVG. QUEUE")));
        foreach (var (name, stats) in snapshot.Profiles)
        {
            var label = Label(name, 14, Ink, true);
            ToolTip.SetTip(label, name);
            var row = LineUp(widths, label, Label(stats.Total.ToString()),
                Label(stats.Failed.ToString(), 14, stats.Failed == 0 ? Ink : "#AC3041", stats.Failed > 0),
                Label(Rate(stats.FailureRate)), Label(Duration(stats.MedianMs)), Label(Duration(stats.P90Ms)),
                Label(Duration(stats.MeanQueueMs)));
            var divider = Box(row, "White", new(0, 10, 0, 0));
            divider.BorderThickness = new(0, 1, 0, 0);
            divider.BorderBrush = Color(Line);
            table.Children.Add(divider);
        }
        return Box(table, "White", new(18), 10);
    }

    Border FailureList(AnalyticsSnapshot snapshot)
    {
        var list = new StackPanel { Spacing = 10 };
        var failed = snapshot.Failures;
        list.Children.Add(Label($"Failed builds ({failed.Length})", 18, Ink, true));
        if (failed.Length == 0)
            list.Children.Add(Label("No failed builds in this selection.", 14, Muted));
        else
        {
            var summary = string.Join("     ·     ", failed.GroupBy(b => b.ErrorCode ?? "Unspecified")
                .OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} × {g.Count()}"));
            list.Children.Add(new TextBlock { Text = summary, FontSize = 13, Foreground = Color("#AC3041"),
                TextWrapping = TextWrapping.Wrap });
        }
        foreach (var b in failed.Take(failureLimit))
        {
            var detail = ActionButton("View failure");
            detail.Click += (_, _) => ShowDetails(b, detail);
            list.Children.Add(LineUp("1.3*,1*,1.5*,Auto,Auto",
                Label($"{b.PlatformName} · {b.AppVersion ?? "—"} ({b.AppBuildVersion ?? "—"})", 14, Ink, true),
                Label(b.BuildProfile ?? "—"), Label(b.ErrorCode ?? "Unspecified", 13, "#AC3041"),
                Label($"{b.CreatedAt.LocalDateTime:MMM d, HH:mm}", 13, Muted), detail));
        }
        if (failed.Length > failureLimit)
        {
            var expand = ActionButton("Show more failures");
            expand.Click += (_, _) => { failureLimit += 12; DrawAnalytics(); };
            list.Children.Add(expand);
        }
        return Box(list, "White", new(18), 10);
    }
}
