using Avalonia.Controls;

namespace QuantumOps;

sealed partial class ExpoClient
{
    internal async Task<Build?> WatchBuild(string projectId, string id, CancellationToken ct)
    {
        if (!Guid.TryParseExact(id, "D", out _)) return null;
        var row = await ResolveProjectBuild(projectId, id, Expo.Queries.ById, ct).ConfigureAwait(false);
        return row?.Project is { Slug.Length: > 0, OwnerAccount.Name.Length: > 0 } p
            ? Summary(row, Expo.Queries.PagePrefix(p.OwnerAccount.Name, p.Slug), p.Slug) : null;
    }

    internal Task<Page> WatchSnapshot(string id, CancellationToken ct) =>
        FetchPage(token ?? throw new UnauthorizedAccessException(), Guid.ParseExact(id, "D").ToString("D"), 0, ct);
}

sealed class ProjectWatch(ExpoProject project)
{
    public ExpoProject Project { get; } = project;
    public ActivityFeed Feed { get; private set; } = new();
    public Build[] Recent { get; private set; } = [];
    public DateTimeOffset? Updated { get; private set; }
    public string? Problem { get; private set; }

    public async Task<List<ActivityItem>> Reconcile(Page page, AlertSettings settings,
        Func<string, string, CancellationToken, Task<Build?>> resolve, CancellationToken ct)
    {
        var pending = Feed.PendingOutside(page.Builds.Take(20).Select(b => b.Id));
        async Task<Build?> Lookup(string id)
        {
            try { return await resolve(Project.Id, id, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested && !ExpoFailure.Denied(e) &&
                (ExpoFailure.Network(e) || e is InvalidDataException or System.Text.Json.JsonException or HttpRequestException))
            {
                // Retry this pending ID on a later poll without losing the fresh page.
                return null;
            }
        }
        var results = await Task.WhenAll(pending.Select(Lookup));
        ct.ThrowIfCancellationRequested();
        return Accept(page, settings, results.OfType<Build>());
    }

    public List<ActivityItem> Accept(Page page, AlertSettings settings, IEnumerable<Build>? extra = null)
    {
        Problem = null;
        Recent = page.Builds.Take(20).ToArray();
        Updated = DateTimeOffset.Now;
        return Feed.Observe(Project.Id, Recent.Concat(extra ?? []), false, settings);
    }

    public void Failed(bool denied)
    {
        Problem = denied ? "Access denied" : "Refresh failed";
        if (!denied) return;
        Recent = [];
        Feed = new();
        Updated = null;
    }
}

partial class MainWindow
{
    ProjectWatch[] projectWatches = [];
    CancellationTokenSource? watchRefresh;
    bool discoveringWatches;

    void StopWatching()
    {
        watchRefresh?.Cancel();
        watchRefresh = null;
        projectWatches = [];
    }

    async Task PickWatches(ExpoClient expo, Button from)
    {
        if (discoveringWatches) return;
        discoveringWatches = true;
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var status = Description("Finding projects…");
        var choices = Stack(false, 6);
        var apply = ActionButton("Start watching", primary: true);
        apply.IsEnabled = false;
        var panel = Stack(false, 10, LineUp("*,Auto", Label("Watch projects", 21, Ink, true), close),
            status, new ScrollViewer { Content = choices, Height = 255 }, apply);
        ShowOverlay(panel, close, from, 650);
        try
        {
            var available = await expo.Discover(lifetime.Token);
            if (lifetime.IsCancellationRequested || ProjectDenied || trigger != from) return;
            status.Text = available.Length == 0 ? "No accessible projects." :
                "Select up to five projects for this session. Applying starts a new activity history.";
            var items = available.Select(p => (Project: p, Toggle: new CheckBox
            {
                Content = p.Label, IsChecked = projectWatches.Any(w => w.Project.Id == p.Id)
            })).ToArray();
            foreach (var item in items) choices.Children.Add(item.Toggle);
            apply.IsEnabled = items.Length > 0;
            apply.Click += async (_, _) =>
            {
                var selection = items.Where(x => x.Toggle.IsChecked == true).ToArray();
                if (selection.Length is < 1 or > 5) { status.Text = "Choose one to five projects."; return; }
                StopWatching();
                projectWatches = selection.Select(x => new ProjectWatch(x.Project)).ToArray();
                HideDetails();
                DrawDashboard();
                await RefreshWatched();
            };
        }
        catch (Exception) { status.Text = "Could not list Expo projects. Check access and retry."; }
        finally { discoveringWatches = false; }
    }

    internal async Task RefreshWatched()
    {
        if (api is not ExpoClient expo || watchRefresh != null || projectWatches.Length == 0 || closing ||
            ProjectDenied || lifetime.IsCancellationRequested) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        watchRefresh = source;
        try
        {
            var batch = new List<ActivityItem>();
            var selectedAtStart = selected.Id;
            foreach (var watch in projectWatches)
            {
                try
                {
                    var page = await expo.WatchSnapshot(watch.Project.Id, source.Token);
                    if (source.IsCancellationRequested) return;
                    var events = await watch.Reconcile(page, preferences.Value, expo.WatchBuild, source.Token);
                    if (watch.Project.Id != selected.Id && watch.Project.Id != selectedAtStart)
                        batch.AddRange(events.Select(e => e with { Title = $"{watch.Project.Label} · {e.Title}", BuildId = null }));
                }
                catch (Exception ex)
                {
                    if (source.IsCancellationRequested) return;
                    watch.Failed(ExpoFailure.Denied(ex));
                }
            }
            if (batch.Count > 0 && preferences.Value.Desktop && !closing)
                TryPopup(batch.Count == 1 ? batch[0] : new($"{batch.Count} project updates",
                    "Open Dashboard to review watched projects.", DateTimeOffset.Now, batch.Any(a => a.Failure)));
        }
        finally
        {
            if (watchRefresh == source)
            {
                watchRefresh = null;
                if (!closing && !lifetime.IsCancellationRequested && current == Section.Dashboard) DrawDashboard();
            }
        }
    }

    Control WatchedPanel(ExpoClient expo)
    {
        var select = ActionButton("Watch projects");
        select.Click += async (_, _) => await PickWatches(expo, select);
        select.IsEnabled = !offline;
        var panel = Stack(false, 8);
        if (projectWatches.Length == 0)
        {
            panel.Children.Add(LineUp("*,Auto", Description("Follow up to five projects in this session."), select));
            return panel;
        }
        var refreshAll = ActionButton(watchRefresh == null ? "Refresh watched" : "Refreshing…");
        refreshAll.IsEnabled = watchRefresh == null;
        refreshAll.Click += async (_, _) => await RefreshWatched();
        var stop = ActionButton("Stop watching");
        stop.Click += (_, _) => { StopWatching(); DrawDashboard(); };
        panel.Children.Add(LineUp("*,Auto,Auto,Auto", Label("Watched projects", 18, Ink, true), select, refreshAll, stop));
        panel.Children.Add(Description("Latest 20 builds per project · Pending builds are followed on refresh · Session only"));
        foreach (var watch in projectWatches)
        {
            var stats = DashboardSnapshot.From(watch.Recent);
            var when = watch.Updated is { } time ? $"Updated {time:T}" : "Waiting for data";
            var recent = watch.Recent.OrderByDescending(b => b.CreatedAt).FirstOrDefault();
            var latest = recent == null ? "" : $"{recent.PlatformName} {recent.AppVersion} · {recent.StatusName}";
            panel.Children.Add(Box(Stack(false, 4, LineUp("*,Auto", Description(watch.Project.Label),
                Label(watch.Problem == null ? when : $"{watch.Problem} · {when}", 13, Muted)),
                Description($"{stats.Active.Length} active · {stats.Finished} finished · {stats.Failed} failed     {latest}")), "White", new(12), 9));
        }
        var changes = projectWatches.SelectMany(w => w.Feed.Items.Select(e => (w.Project.Label, Event: e)))
            .OrderByDescending(x => x.Event.Time).Take(12).ToArray();
        panel.Children.Add(Label("Project activity", 16, Ink, true));
        if (changes.Length == 0) panel.Children.Add(Description("No matching changes since monitoring started."));
        foreach (var change in changes)
            panel.Children.Add(Description($"{change.Event.Time:t} · {change.Label} · {change.Event.Title} · {change.Event.Description}"));
        return panel;
    }
}
