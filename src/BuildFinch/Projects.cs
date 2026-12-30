using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

sealed class ProjectStorage(string root)
{
    readonly LocalFile<ExpoProject[]> recent = new(root, "projects.json");
    public ExpoProject[] Recent() => (recent.Read() ?? [])
        .Where(p => p is { Slug.Length: > 0 } && Guid.TryParseExact(p.Id, "D", out var id) && p.Id == id.ToString("D"))
        .DistinctBy(p => p.Id).Take(12).ToArray();
    public bool Remember(ExpoProject project) => recent.Save(Recent().Prepend(project).DistinctBy(p => p.Id).Take(12).ToArray());

    readonly LocalFile<ExpoProject> pinned = new(root, "default-project.json");
    readonly LocalFile<string> legacy = new(root, "legacy-project.json");

    public ExpoProject? Default => pinned.Read() is { Slug.Length: > 0 } p &&
        Guid.TryParseExact(p.Id, "D", out var id) && p.Id == id.ToString("D") ? p : null;
    public ExpoProject Startup => Default ?? Recent().FirstOrDefault() ?? ExpoProject.Unselected;
    public bool Pin(ExpoProject? project) => project == null ? pinned.Save(null) :
        Guid.TryParseExact(project.Id, "D", out var id) && project.Id == id.ToString("D") &&
        !string.IsNullOrWhiteSpace(project.Slug) && pinned.Save(project);

    // Only associate root-level data with a known legacy ID. Never infer it from the last open project.
    public string Folder(string id)
    {
        var key = Guid.ParseExact(id, "D").ToString("D");
        var folder = Path.Combine(root, "projects", key);
        if (PrivateSession.Enabled || Directory.Exists(folder)) return folder;
        if (legacy.Read() == key || UpgradeProfile.Read(root)?.Project == key) return root;
        if (new CatalogCache(root).Read(ExpoClient.Key(key)) != null)
        {
            legacy.Save(key);
            return root;
        }
        return folder;
    }

    public void ClearCatalogs()
    {
        if (PrivateSession.Enabled) { PrivateSession.Clear("catalog.json"); return; }
        new CatalogCache(root).Clear();
        var folder = Path.Combine(root, "projects");
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var dir in Directory.EnumerateDirectories(folder))
                if (Guid.TryParseExact(Path.GetFileName(dir), "D", out _) &&
                    !File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                    new CatalogCache(dir).Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Forget() { recent.Save(null); Pin(null); ClearCatalogs(); }
}

partial class MainWindow
{
    readonly ProjectStorage projects;
    readonly Dictionary<string, ActivityFeed> feeds = [];
    ExpoProject selected = ExpoProject.Unselected;
    CancellationTokenSource? pickerLifetime;

    Control ProjectButton()
    {
        projectOwner.IsVisible = false;
        var label = Stack(false, 1, projectOwner, project);
        label.Margin = new(40, 0, 26, 0);
        var chevron = SideIcon("M6 9L12 15L18 9", NavText);
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        chevron.Width = chevron.Height = 16;
        chevron.Margin = new(0, 0, 9, 0);
        var tile = Box(new Grid { Children = { IconSlot(SideIcon(SwitchIcon, Mint)), Expanded(label),
            Expanded(chevron) } }, "#263D58", new(0), 8);
        tile.Height = 42;
        if (api is not ExpoClient expo) return tile;
        var button = switchProject = SideButton("Switch project");
        button.Content = tile;
        button.Click += (_, _) => OpenProjectPicker(expo, button);
        return button;
    }

    void OpenProjectPicker(ExpoClient expo, Button button)
    {
        if (overlay.IsVisible || !workspaceReady) return;
        CloseDrawer();
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var picker = ProjectPicker(expo, null, close, async (id, ct) =>
        {
            if (busy || picking) return "Wait for the current refresh or save dialog to finish.";
            busy = true;
            Page first;
            try { first = await expo.Switch(id, ct); }
            finally { busy = false; }
            HideDetails();
            UseProject(expo, first);
            await Load(false, initial: first);
            return null;
        });
        ShowOverlay(picker, close, button, 735);
    }

    void UseProject(ExpoClient expo, Page? first)
    {
        var key = ExpoClient.Key(expo.ActiveId);
        var folder = projects.Folder(expo.ActiveId);
        cache = new(folder);
        filtersFile = new(folder, "filters.json");
        if (!feeds.TryGetValue(key, out var feed)) feeds[key] = feed = new ActivityFeed(folder);
        activity = feed;
        if (first != null)
        {
            selected = new(expo.ActiveId, first.ProjectName, first.Owner);
            if (!sessionOnly && !projects.Remember(selected))
                preferencesStatus.Text = "Could not remember this project. Check local storage.";
        }
        UpdateDefaultProject();
        if (path == "" || path == key) return;
        // No old catalog, filter, diagnostic or tray action may target the new project.
        trayQr?.Close();
        popupWindow?.Close();
        check = null;
        diagnosticsStatus.Text = "";
        downloadNotice.Text = notice.Text = "";
        builds.Clear();
        older.Clear();
        starred.Clear();
        offset = favoriteIndex = 0;
        hasMore = false;
        lastRefresh = null;
        platform.SelectedIndex = format.SelectedIndex = status.SelectedIndex = environment.SelectedIndex = 0;
        search.Text = "";
        onlyFavorites.IsChecked = false;
        navigate(Section.Dashboard);
        ResetFavorites();
        ResetAnalytics();
        ResetCosts();
    }

    void ClosePicker()
    {
        pickerLifetime?.Cancel();
        pickerLifetime?.Dispose();
        pickerLifetime = null;
    }

    Control ProjectPicker(ExpoClient expo, Func<Task<string?>>? credential, Button close,
        Func<string, CancellationToken, Task<string?>> choose, ExpoProject[]? initial = null)
    {
        ClosePicker();
        pickerLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = pickerLifetime.Token;
        var searchProjects = new TextBox { Watermark = "Search by account or project, or paste a project ID", MaxLength = 128 };
        var refreshProjects = ActionButton("Reload");
        var rows = new StackPanel { Spacing = 8 };
        var hint = new TextBlock { Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var recent = initial == null ? projects.Recent() : [];
        ExpoProject[] discovered = initial ?? [];
        var selecting = false;
        async Task Select(string id)
        {
            if (selecting || ct.IsCancellationRequested) return;
            selecting = true;
            rows.IsEnabled = refreshProjects.IsEnabled = searchProjects.IsEnabled = false;
            hint.Text = "Checking project access…";
            try
            {
                var error = await choose(id, ct);
                if (!ct.IsCancellationRequested) sessionLog.History.Record(error == null ? DiagnosticCode.ProjectSelected : DiagnosticCode.ProjectFailed);
                if (!ct.IsCancellationRequested && error != null) hint.Text = error;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception error)
            {
                sessionLog.History.Record(DiagnosticCode.ProjectFailed);
                hint.Text = ExpoFailure.Denied(error) ? "Could not open this project. Expo denied access." :
                    ExpoFailure.Network(error) ? "Cannot reach Expo. Check your connection and retry." :
                    "Could not open this project. Check the project ID and retry.";
            }
            finally
            {
                selecting = false;
                rows.IsEnabled = refreshProjects.IsEnabled = searchProjects.IsEnabled = true;
            }
        }

        void RenderProjects()
        {
            rows.Children.Clear();
            var term = searchProjects.Text?.Trim() ?? "";
            var all = recent.Append(selected).Concat(discovered).Where(p => p.Id.Length > 0)
                .GroupBy(p => p.Id).Select(group => group.LastOrDefault(p => p.Owner != null) ?? group.First())
                .Where(p => p.Label.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    p.Id.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (all.Count == 0 && Guid.TryParseExact(term, "D", out var id))
                all.Add(new(id.ToString("D"), "Open by project ID", null));
            if (all.Count == 0) rows.Children.Add(EmptyCard("No matches. Try a full Expo project ID."));
            foreach (var entry in all)
            {
                var active = workspaceReady && entry.Id == selected.Id;
                var open = ActionButton(active ? "Current" : "Open project", primary: !active);
                open.IsEnabled = !active;
                open.Click += async (_, _) => await Select(entry.Id);
                var title = Label(entry.Label, 15, Ink, true);
                ToolTip.SetTip(title, entry.Label);
                rows.Children.Add(Box(LineUp("*,Auto", Stack(false, 5, title, Label(entry.Id, 12, Muted)), open),
                    active ? "#E6F0FF" : "#F4F7FB", new(14, 12), 9));
            }
        }

        async Task Discover()
        {
            refreshProjects.IsEnabled = false;
            hint.Text = "Looking up projects in Expo…";
            try
            {
                var value = credential == null ? null : await credential();
                if (ct.IsCancellationRequested) return;
                if (credential != null && string.IsNullOrWhiteSpace(value))
                {
                    hint.Text = "Enter your token first to list projects, or paste a project ID above.";
                    return;
                }
                discovered = await expo.Discover(ct, value);
                if (ct.IsCancellationRequested || selecting) return;
                hint.Text = $"{discovered.Length} available in Expo · Recent projects appear first.";
                RenderProjects();
            }
            catch (Exception error)
            {
                if (!selecting) hint.Text = ExpoFailure.Denied(error) ? "Expo denied project discovery. Try a project ID." :
                    ExpoFailure.Network(error) ? "Cannot reach Expo. Check your connection and retry." :
                    "Expo could not list projects. Try a recent project or paste its ID.";
            }
            finally { refreshProjects.IsEnabled = !selecting; }
        }
        refreshProjects.Click += async (_, _) => await Discover();
        searchProjects.TextChanged += (_, _) => RenderProjects();
        RenderProjects();
        if (initial == null) _ = Discover();
        else hint.Text = initial.Length == 0 ? "No projects found. Paste a project ID or reload." :
            "Choose a project to open. You can set a default in Settings.";
        var top = Stack(false, 14, LineUp("*,Auto", Label("Expo projects", 23, Ink, true), close),
            LineUp("*,Auto", searchProjects, refreshProjects), hint);
        top.Margin = new(0, 0, 0, 14);
        DockPanel.SetDock(top, Dock.Top);
        return new DockPanel { Children = { top, new ScrollViewer { Content = rows } } };
    }
}
