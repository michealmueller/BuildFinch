using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Globalization;

namespace BuildFinch;

partial class MainWindow : Window
{
    const string Ink = "#15233B", Muted = "#576B83", Line = "#DEE5EE", Accent = "#175BD4";
    readonly BuildsClient api;
    readonly Func<FilePickerSaveOptions, Task<string?>> pickFile;
    readonly List<Build> builds = [];
    readonly StackPanel rows = new();
    readonly ScrollViewer scroll = new();
    readonly TextBlock project = Label("Connecting…", 13, "White", true);
    readonly TextBlock projectOwner = Label("", 11, "#B0C5DA");
    readonly TextBlock updated = Label("", 13, Muted);
    readonly TextBlock notice = Label("Connecting to BuildFinch…", 13, Muted);
    readonly TextBlock count = Label("", 13, Muted);
    readonly Button refresh = ActionButton("Refresh", "M14 7 A6 6 0 1 0 14 11 M14 2 V7 H9");
    readonly Button more = ActionButton("Load older builds");
    readonly Button cancel = ActionButton("Cancel");
    readonly ComboBox platform = Filter(148, "All platforms", "Android", "iOS");
    readonly ComboBox format = Filter(150, "All formats", "Installable", "APK", "AAB", "IPA", "Other files");
    readonly Button savedFilters = ActionButton("Saved filters");
    readonly Button compare = ActionButton("Compare builds");
    readonly Func<Uri, Task<bool>> openUri;
    readonly ComboBox status = Filter(144, "All statuses", "Finished", "Failed", "Building", "Queued", "Canceled");
    readonly ComboBox environment = Filter(172, "All environments", "Production", "Preview", "Development", "Staging", "Other");
    readonly CheckBox onlyFavorites = new() { Content = "Favorites", VerticalAlignment = VerticalAlignment.Center };
    readonly Favorites favorites;
    CatalogCache cache;
    HashSet<string> starred = [];
    readonly List<Build> older = [];
    readonly TextBox search = new() { Watermark = "Search builds", MaxLength = 128, CornerRadius = new(7) };
    readonly CancellationTokenSource lifetime = new();
    readonly DownloadManager downloads;
    bool picking;
    string path = "";
    int offset;
    bool busy, closing;

    static IBrush Color(string value) => Palette.Get(value);
    static TextBlock Label(string text, double size = 14, string color = Ink, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = Color(color), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    static StackPanel Stack(bool horizontal, double gap, params Control[] controls)
    {
        var panel = new StackPanel { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in controls) panel.Children.Add(item);
        return panel;
    }
    static Grid LineUp(string sizes, params Control[] items)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(sizes), ColumnSpacing = 12 };
        for (int i = 0; i < items.Length; i++) { Grid.SetColumn(items[i], i); grid.Children.Add(items[i]); }
        return grid;
    }
    static Border Box(Control content, string bg, Thickness pad, int radius = 0) => new()
    {
        Background = Color(bg == "White" ? Palette.Surface : bg), Padding = pad, Child = content, CornerRadius = new(radius)
    };
    static PathIcon Glyph(string data, string color, int size = 15) =>
        new() { Data = Geometry.Parse(data), Foreground = Color(color), Width = size, Height = size };
    static Button ActionButton(string text, string? icon = null, bool primary = false)
    {
        var color = primary ? Palette.OnPrimary : Ink;
        var label = Label(text, 13, color, true);
        var b = new Button { Content = icon == null ? label : Stack(true, 7, Glyph(icon, color), label),
            Background = Color(primary ? Palette.Primary : Palette.Surface), BorderBrush = Color(primary ? Palette.Primary : "#D3DDE9"),
            CornerRadius = new(7), Padding = new(12, 8), VerticalAlignment = VerticalAlignment.Center };
        b.PointerEntered += (_, _) => b.Background = Color(primary ? "#124CB3" : "#EFF4FC");
        b.PointerExited += (_, _) => b.Background = Color(primary ? Palette.Primary : Palette.Surface);
        Avalonia.Automation.AutomationProperties.SetName(b, text);
        return b;
    }
    static ComboBox Filter(double width, params string[] values) => new()
        { ItemsSource = values, SelectedIndex = 0, Width = width, CornerRadius = new(7) };

    const string Columns = "1.4*,1.15*,1*,1.05*,352";
    public MainWindow(DiagnosticLog log) : this(new ExpoClient(), vault: PrivateSession.Enabled ? new MemoryVault() : UpgradeProfile.Vault(),
        enableTray: true, updateClient: new UpdateClient(), log: log) { }

    readonly DomainHealth? domainChecks;
    internal MainWindow(BuildsClient client, Func<FilePickerSaveOptions, Task<string?>>? picker = null,
        Favorites? store = null, string? historyFile = null, AlertPreferences? settings = null,
        Action<ActivityItem>? popup = null, AppPreferences? appSettings = null, ICredentialStore? vault = null,
        Func<Uri, Task<bool>>? browser = null, bool enableTray = false, ILoginStartup? login = null,
        Func<Task<string?>>? backupPicker = null, ITrayHost? trayHost = null, UpdateClient? updateClient = null,
        UpdateInstaller? installer = null, Func<Uri, CancellationToken, Task<ServiceReading>>? serviceProbe = null,
        DomainHealth? domainChecks = null, DiagnosticLog? log = null)
    {
        api = client;
        this.domainChecks = domainChecks;
        openUri = browser ?? (uri => Launcher.LaunchUriAsync(uri));
        this.vault = vault;
        configuration = appSettings ?? new AppPreferences(historyFile == null ? null :
            Path.Combine(Path.GetDirectoryName(historyFile)!, "settings.json"));
        sessionLog = new(log);
        sourceFile = new(configuration.Folder, "update-source.json");
        updates = updateClient ?? new UpdateClient();
        updateInstaller = installer ?? new UpdateInstaller(log: log);
        // Production supplies a GitHub client. Isolated window fixtures never contact a live service.
        updateSource = sourceFile.Read() ?? (updateClient != null ? UpdateClient.GitHub : "");
        updateHistoryFile = new(configuration.Folder, "update-history.json");
        updateHistory = updateHistoryFile.Read() ?? new();
        journal = new(configuration.Folder, log);
        journal.Observe(AppPreferences.Version, updateHistory, configuration.Folder);
        RecoverUpdates();
        openBackup = backupPicker ?? SelectBackup;
        updateTimer.Tick += async (_, _) => await CheckUpdates();
        reminderTimer.Tick += async (_, _) => { reminderTimer.Stop(); await CheckUpdates(); };
        projects = new(configuration.Folder);
        budgets = new(configuration.Folder);
        if (api is ExpoClient) selected = projects.Startup;
        cache = new(configuration.Folder);
        activity = new(configuration.Folder);
        filtersFile = new(configuration.Folder, "filters.json");
        this.login = login ?? new LoginStartup();
        ActualThemeVariantChanged += (_, _) => Palette.Apply(ActualThemeVariant);
        ApplyAppearance();
        preferences = settings ?? new AlertPreferences();
        showPopup = popup ?? ShowPopup;
        monitor = new(configuration.Folder, lifetime.Token, serviceProbe);
        monitor.Alert += TryPopup;
        monitor.CheckCompleted += up => sessionLog.History.Record(up ? DiagnosticCode.ServiceCheck : DiagnosticCode.ServiceCheckFailed);
        var pruneTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        pruneTimer.Tick += (_, _) => monitor.Prune();
        void SchedulePrune()
        {
            if (monitor.Options.RetentionDays > 0 && !lifetime.IsCancellationRequested) pruneTimer.Start();
            else pruneTimer.Stop();
        }
        monitor.Changed += SchedulePrune;
        watches = new(configuration.Folder, domainChecks ?? DomainHealth.Create(), lifetime.Token);
        watches.CheckCompleted += ok => sessionLog.History.Record(ok ? DiagnosticCode.DomainCheck : DiagnosticCode.DomainCheckFailed);
        watches.Notify += item => { if (!monitor.Muted) TryPopup(item); };
        watchTimer.Tick += async (_, _) =>
        {
            watchTimer.Stop();
            await watches.Run();
            ScheduleWatches();
            SchedulePrune();
        };
        void ScheduleWatches()
        {
            watchTimer.Stop();
            pruneTimer.Stop();
            if (watches.NextDelay(DateTimeOffset.UtcNow) is not { } delay) return;
            watchTimer.Interval = delay;
            watchTimer.Start();
        }
        watches.Changed += ScheduleWatches;
        monitor.Changed += ScheduleServices;
        ServiceTimer.Tick += async (_, _) =>
        {
            ScheduleNextCheck();
            await monitor.CheckAll();
        };
        downloads = new DownloadManager(client, historyFile);
        downloads.Started += () => sessionLog.History.Record(DiagnosticCode.DownloadStarted);
        downloads.Changed += () => displayUpdate?.Invoke();
        favorites = store ?? new Favorites();
        pickFile = picker ?? PickLocalFile;
        Title = $"BuildFinch {AppPreferences.Version}";
        using (var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://BuildFinch/BuildFinch.ico")))
            Icon = new WindowIcon(icon);
        if (enableTray || trayHost != null) SetupTray(trayHost);
        MinWidth = 800; MinHeight = 400;
        var screen = Screens.Primary;
        Width = screen == null ? 1280 : Math.Clamp(screen.WorkingArea.Width / screen.Scaling - 24, MinWidth, 1280);
        Height = screen == null ? 800 : Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 48, MinHeight, 800);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RestoreWindowPlacement();
        Background = Color("#F4F7FB");
        savedFilters.Click += (_, _) => ShowFilters(savedFilters);
        var heading = LineUp("*,Auto,Auto,Auto,Auto", Label("Builds", 29, Ink, true), updated, savedFilters, compare, refresh);
        compare.IsEnabled = false;
        compare.Click += (_, _) => ShowComparison(compare);
        ToolTip.SetTip(compare, "Compare any two loaded builds");
        ToolTip.SetTip(format, "Installable includes Android APKs and internal iOS IPAs for eligible devices.");
        var filters = LineUp("*,Auto,Auto,Auto,Auto,Auto", search, platform, environment, status, format, onlyFavorites);
        var top = Stack(false, 17, heading, filters);
        top.Margin = new(0, 21, 0, 16);
        var card = BuildTable(scroll, rows);
        var bottom = LineUp("Auto,*,Auto,Auto", count, notice, cancel, more);
        bottom.Height = 64;
        var main = new DockPanel { Margin = new(30, 0) };
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        var workbench = SetupWorkbench(out var masthead);
        var center = new Border();
        DockPanel.SetDock(masthead, Dock.Top);
        main.Children.Add(masthead);
        main.Children.Add(top); main.Children.Add(bottom);
        main.Children.Add(center);
        void ApplyLayout()
        {
            masthead.IsVisible = UsingWorkbench && !configuration.Value.Frameless;
            center.Child = UsingWorkbench ? workbench : card;
            bool tight = configuration.Value.CompactDensity;
            main.Margin = UsingWorkbench ? new(14, 0) : new(tight ? 18 : 30, 0);
            top.Margin = UsingWorkbench || tight ? new(0, 10) : new(0, 21, 0, 16);
            top.Spacing = UsingWorkbench || tight ? 8 : 17;
            bottom.Height = UsingWorkbench || tight ? 42 : 64;
        }
        main.AttachedToVisualTree += (_, _) => ApplyLayout();
        (sharingPanel, var sharingNotice) = DiagnosticSharing();
        var layout = SetupNavigation(main);
        DockPanel.SetDock(sessionWarning, Dock.Top);
        DockPanel.SetDock(sharingNotice, Dock.Top);
        var shell = new DockPanel { Children = { sharingNotice, TrayTip(), sessionWarning, layout } };
        var viewport = new ScrollViewer { Content = shell, Name = "WorkspaceViewport" };
        var content = new Grid { Children = { viewport, overlay } };
        var workspace = new Grid { Children = { content, closePrompt } };
        closePrompt.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) content.IsEnabled = !closePrompt.IsVisible;
        };
        // Use the available space after interface scaling. Scroll below the minimum layout size.
        void FitWorkspace(double width, double height)
        {
            // Frameless moves Quick search out of the sidebar and into the fixed caption.
            var minimumHeight = configuration.Value.Frameless ? 540 - CaptionHeight : 540;
            viewport.HorizontalScrollBarVisibility = width < 1040 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            viewport.VerticalScrollBarVisibility = height < minimumHeight ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            shell.Width = width < 1040 ? 1040 : double.NaN;
            shell.Height = height < minimumHeight ? minimumHeight : double.NaN;
        }
        FitWorkspace(Width, Height);
        workspace.SizeChanged += (_, args) =>
        {
            FitWorkspace(args.NewSize.Width, args.NewSize.Height);
            FitSidebar(args.NewSize.Height);
            bool compact = args.NewSize.Width < CompactAt;
            if (narrow != compact && args.NewSize.Width > 0)
            {
                narrow = compact;
                drawer = false;
                LayoutSidebar();
            }
        };
        scaledWorkspace.Child = workspace;
        Content = SetupWindowFrame(scaledWorkspace);
        if (configuration.Value.ShowHome) navigate(Section.Home);
        AddHandler(PointerWheelChangedEvent, ZoomWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        overlay.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) shell.IsEnabled = !overlay.IsVisible;
        };
        AddHandler(KeyDownEvent, Shortcut, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        cancel.IsVisible = more.IsVisible = false;
        cancel.Click += (_, _) => { if (downloads.Jobs.Count == 1) downloads.Cancel(downloads.Jobs[0]); };
        refresh.Click += async (_, _) => await Load(false);
        more.Click += async (_, _) => await Load(true);
        search.TextChanged += (_, _) => Render();
        platform.SelectionChanged += (_, _) => Render();
        format.SelectionChanged += (_, _) => Render();
        status.SelectionChanged += (_, _) => Render();
        environment.SelectionChanged += (_, _) => Render();
        onlyFavorites.IsCheckedChanged += (_, _) =>
        {
            Render();
            if (onlyFavorites.IsChecked == true) _ = FetchFavorites();
        };
        expiryTimer.Tick += (_, _) => UpdateAvailability();
        RefreshTimer.Tick += async (_, _) => await AutoRefresh();
        Opened += (_, _) =>
        {
            ScheduleWatches();
            _ = watches.Run();
            ScheduleUpdates(true);
            if (HasServices && !ServiceTimer.IsEnabled)
            {
                ScheduleServices();
                _ = monitor.CheckAll();
            }
            if (!startupOpened)
            {
                startupOpened = true;
                if (!configuration.Value.ShowHome || hideOnLogin) openExpo();
            }
        };
        Closing += (_, e) =>
        {
            if (!quitting && update.State == UpdateState.Installing) { e.Cancel = true; return; }
            if (CanHideOnClose(e.CloseReason))
            {
                e.Cancel = true;
                if (configuration.Value.BackgroundConfirmed) SendToTray();
                else ConfirmBackground();
                return;
            }
            if (downloads.Jobs.Count == 0) return;
            e.Cancel = true; closing = true; downloads.Shutdown();
        };
        Closed += (_, _) =>
        {
            ClearInspector();
            CancelAnalytics();
            CancelCosts();
            ClosePicker();
            tray?.Dispose();
            StopWatching();
            RefreshTimer.Stop();
            expiryTimer.Stop();
            updateTimer.Stop();
            reminderTimer.Stop();
            ServiceTimer.Stop();
            watchTimer.Stop();
            lifetime.Cancel();
            updates.Dispose();
            popupWindow?.Close();
            qrImage?.Dispose();
            api.Dispose();
        };
    }

    internal Task AutoRefresh() =>
        preferences.Value.Seconds == 0 || closing || lifetime.IsCancellationRequested
            ? Task.CompletedTask : Task.WhenAll(Load(false, true), RefreshWatched());

    async Task Load(bool append, bool automatic = false, Page? initial = null, CachedCatalog? cached = null)
    {
        if (busy || closing || lifetime.IsCancellationRequested) return;
        busy = true;
        UpdateSidebarStatus();
        CancelAnalytics();
        if (!append) CancelCosts();
        analyticsRefresh.IsEnabled = dashboardRefresh.IsEnabled = onlyFavorites.IsEnabled = more.IsEnabled = refresh.IsEnabled = false;
        if (!automatic) notice.Text = "Fetching builds…";
        try
        {
            var target = append ? path : await api.ProjectPath(lifetime.Token);
            var start = append ? offset : 0;
            var page = cached != null ? new Page("expo", cached.Name, cached.Builds)
                : initial ?? await api.List(target, start, lifetime.Token);
            if (!append && api is ExpoClient)
            {
                var same = automatic && access.State == ProjectState.Online && target == path && access.Account == page.Access;
                ApplyAccess(cached != null ? new(ProjectState.Offline) :
                    same ? access : new(ProjectState.Online, page.Access));
                if (path.Length == 0 && configuration.Value.StartPage == "Costs" && Allowed(Section.Costs))
                    navigate(Section.Costs);
            }
            var fresh = page.Builds.ToList();
            var full = page.Builds.Length == 20;
            // Refresh the user's loaded pages together. A failed request must not
            // replace the visible catalog with a partial result.
            while (automatic && target == path && full && fresh.Count < offset)
            {
                var next = await api.List(target, fresh.Count, lifetime.Token);
                fresh.AddRange(next.Builds);
                full = next.Builds.Length == 20;
            }
            var scope = page.Source + "/" + target;
            var extra = new List<Build>();
            if (!append && target == path && page.Source == "expo")
            {
                var missing = activity.PendingOutside(fresh.Select(b => b.Id));
                var tracked = await Task.WhenAll(missing.Select(id => api.Favorite(target, id, lifetime.Token)));
                extra.AddRange(tracked.OfType<Build>());
            }
            if (lifetime.IsCancellationRequested) return;
            var automaticFiles = !append && !offline && cached == null && target == path && page.Source == "expo"
                ? BuildAutomation.Completions(fresh.Concat(extra), builds, lastRefresh != null, activity.WasRunning, activity.IsUnseen).ToArray() : [];
            var recovering = offline;
            offline = cached != null;
            path = target;
            if (api is ExpoClient && page.Owner != null && (selected.Slug != page.ProjectName || selected.Owner != page.Owner))
            {
                selected = new(selected.Id, page.ProjectName, page.Owner);
                if (!sessionOnly) projects.Remember(selected);
            }
            project.Text = page.ProjectName;
            projectOwner.IsVisible = api is ExpoClient && selected.Owner != null;
            projectOwner.Text = projectOwner.IsVisible ? "@" + selected.Owner : "";
            if (!append) { builds.Clear(); older.Clear(); }
            offset = start + fresh.Count;
            builds.AddRange(fresh.ExceptBy(builds.Select(b => b.Id).ToArray(), b => b.Id));
            hasMore = full && !offline;
            analyticsHistory = new(builds.ToArray(), offset, hasMore || offline);
            if (!append) lastRefresh = cached?.Updated ?? DateTimeOffset.Now;
            if (api is ExpoClient && !sessionOnly)
                credentialInfo.Text = offline ? $"Offline. Token saved in {VaultName}. Refresh to reconnect." :
                    $"Connected directly to Expo. Token saved in {VaultName}.";
            dataSource = page.Source == "sample" ? "Sample data" : sessionOnly ? "Expo · Session only" : "Expo";
            UpdateConnection();
            if (!automatic || recovering) notice.Text = "";
            var batch = activity.Observe(scope, fresh.Concat(extra), append, preferences.Value);
            try { starred = favorites.Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                starred = [];
                notice.Text = "Could not read saved favorites.";
            }
            if (!offline)
            {
                if (onlyFavorites.IsChecked == true || current == Section.Favorites) await LoadOlderFavorites();
                else if (!append && starred.Count > 0) await CheckOlderFavorites();
                batch.AddRange(ExpirationAlerts());
                try { QueueAutomatic(automaticFiles); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    notice.Text = "Check the automatic download folder.";
                }
                SaveCatalog();
            }
            else notice.Text = "Offline · Browsing saved builds. Refresh to reconnect.";
            if (!automatic || recovering) sessionLog.Connection(cached: offline);
            else sessionLog.History.Sharing?.CountRefresh();
            Publish(batch);
            if (UsingWorkbench && !append && !automatic && inlineLog != null) reloadInspector = true;
            Render(append || automatic);
            if (showingDownloads) DrawDownloads();
            if (current == Section.Settings) UpdateDiagnostics();
        }
        catch (Exception ex)
        {
            if (lifetime.IsCancellationRequested) return;
            sessionLog.Connection(ex);
            if (api is ExpoClient && ex is InvalidDataException) cache.Clear();
            offline = true;
            ApplyAccess(new(ExpoFailure.Denied(ex) || ProjectDenied ? ProjectState.Denied :
                ExpoFailure.Network(ex) ? ProjectState.Offline : ProjectState.Unavailable));
            if (current == Section.Settings) UpdateDiagnostics();
            if (api is ExpoClient && !sessionOnly) credentialInfo.Text = $"Refresh failed. Token saved in {VaultName}.";
            UpdateConnection();
            if (builds.Count == 0 && lastRefresh == null) project.Text = "Disconnected";
            notice.Text = ProjectDenied ? "Expo denied access. Check your token or switch projects." :
                "Could not load builds. Check Expo access and click Refresh.";
            Render(true);
            if (showingDownloads) DrawDownloads();
        }
        finally
        {
            busy = false;
            UpdateSidebarStatus();
            analyticsRefresh.IsEnabled = dashboardRefresh.IsEnabled = onlyFavorites.IsEnabled = refresh.IsEnabled = true;
            if (current == Section.Analytics) RefreshAnalytics();
            if (!append || offline) RefreshCosts();
            more.IsEnabled = !offline;
            UpdateTray();
            if (current == Section.Dashboard) DrawDashboard();
        }
    }

    readonly DispatcherTimer expiryTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    internal void UpdateAvailability()
    {
        if (busy || closing || !workspaceReady || lifetime.IsCancellationRequested ||
            !builds.Concat(older).Any(b => b.ExpirationDate != null)) return;
        if (!offline && ExpirationAlerts() is { Count: > 0 } alerts) Publish(alerts);
        if (current is Section.Builds or Section.Favorites) Render(true);
        if (current == Section.Dashboard) DrawDashboard();
        UpdateTray();
    }

    bool hasMore;
    int favoriteIndex;
    void SaveCatalog()
    {
        if (configuration.Value.CacheBuilds && !sessionOnly && !offline && api is ExpoClient &&
            lastRefresh is { } time && !cache.Save(path, selected.Slug, time, builds.Concat(older)))
            notice.Text = cache.Warning;
    }

    async Task CheckOlderFavorites()
    {
        var missing = starred.Except(builds.Select(b => b.Id)).ToArray();
        if (missing.Length == 0) return;
        // Rotate through older favorites without unbounded requests on each poll.
        favoriteIndex %= missing.Length;
        var group = missing.Concat(missing).Skip(favoriteIndex).Take(Math.Min(4, missing.Length));
        var saved = await Task.WhenAll(group.Select(id => api.Favorite(path, id, lifetime.Token)));
        favoriteIndex = (favoriteIndex + 4) % missing.Length;
        older.AddRange(saved.OfType<Build>());
    }

    List<ActivityItem> ExpirationAlerts() => activity.Expiring(
        builds.Concat(older).Where(b => starred.Contains(b.Id)), preferences.Value);
    async Task LoadOlderFavorites()
    {
        var missing = starred.Except(builds.Concat(older).Select(b => b.Id)).ToArray();
        if (missing.Length == 0) return;
        onlyFavorites.IsEnabled = refresh.IsEnabled = false;
        notice.Text = "Loading saved builds…";
        try
        {
            foreach (var group in missing.Chunk(4))
            {
                var results = await Task.WhenAll(group.Select(id => api.Favorite(path, id, lifetime.Token)));
                older.AddRange(results.OfType<Build>());
            }
            notice.Text = starred.Except(builds.Concat(older).Select(b => b.Id)).Any()
                ? "Some saved builds are unavailable." : "";
            Render();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { onlyFavorites.IsEnabled = refresh.IsEnabled = !busy; }
    }

    void ToggleFavorite(Build b)
    {
        try
        {
            starred = favorites.Set(path, b.Id, !starred.Contains(b.Id));
            if (!offline && starred.Contains(b.Id)) Publish(ExpirationAlerts());
            Render(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            notice.Text = "Could not save favorites. Check local storage.";
        }
    }

    void Render(bool keepPosition = false)
    {
        if (current == Section.Favorites) { DrawFavorites(); return; }
        if (!keepPosition) scroll.Offset = default;
        rows.Children.Clear();
        bool saved = onlyFavorites.IsChecked == true;
        more.IsVisible = hasMore && !saved && !offline;
        var list = saved ? builds.Concat(older).DistinctBy(b => b.Id).Where(b => starred.Contains(b.Id))
            .OrderByDescending(b => b.CreatedAt).ToList() : builds;
        compare.IsEnabled = builds.Count + older.Count >= 2;
        var matches = new List<Build>();
        foreach (var b in list)
        {
            if (platform.SelectedIndex > 0 && b.PlatformName != (string?)platform.SelectedItem) continue;
            if (format.SelectedIndex == 1 && !b.Installable) continue;
            if (format.SelectedIndex is >= 2 and <= 4 && b.FileType?.ToUpperInvariant() != (string?)format.SelectedItem) continue;
            if (format.SelectedIndex == 5 && b.FileType is null or "apk" or "ipa" or "aab") continue;
            if (status.SelectedIndex > 0 && b.StatusName != (string?)status.SelectedItem) continue;
            if (environment.SelectedIndex > 0 && b.EnvironmentName != (string?)environment.SelectedItem) continue;
            if (!$"{b.AppVersion} {b.AppBuildVersion} {b.BuildProfile} {b.Id}".Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) continue;
            matches.Add(b);
        }
        count.Text = $"{matches.Count} of {list.Count} " + (saved ? "favorites" : "loaded");
        if (UsingWorkbench)
        {
            DrawWorkbench(matches);
            return;
        }
        foreach (var b in matches) rows.Children.Add(Row(b));
        if (rows.Children.Count == 0)
            rows.Children.Add(Box(Label(saved && starred.Count == 0 ? "Star a build to see it here." :
                builds.Count == 0 && !saved ? "No builds loaded" : "No matches. Try another filter.", 15, Muted), "White", new(22)));
    }

    static Border BuildStatusBadge(Build b)
    {
        var (fg, bg) = b.Status switch
        {
            "FINISHED" => ("#087253", "#E1F7EE"), "ERRORED" => ("#AC3041", "#FFECEF"),
            "CANCELED" => (Muted, "#EFF2F6"), _ => (Accent, "#E6F0FF")
        };
        var badge = Box(Stack(true, 6, Box(new Border { Width = 7, Height = 7 }, fg, new(0), 4),
            Label(b.StatusName, 12, fg, true)), bg, new(10, 5), 15);
        badge.HorizontalAlignment = HorizontalAlignment.Left; badge.VerticalAlignment = VerticalAlignment.Center;
        return badge;
    }

    Control Row(Build b)
    {
        var version = Stack(false, 4, Label(b.PlatformName, 14, Ink, true),
            Label($"{b.AppVersion ?? "—"}  ({b.AppBuildVersion ?? "—"})", 13, Muted));
        var profile = Stack(false, 4, Label(b.BuildProfile ?? "—"),
            Label(b.IsExpired ? "Expired" : b.FileType?.ToUpperInvariant() ?? "No archive", 12, Muted));
        if (!b.IsExpired && b.Remaining is { } left)
            profile.Children.Add(Label(left, 12, b.ExpiringSoon ? "#98362D" : Muted, b.ExpiringSoon));
        var badge = BuildStatusBadge(b);
        var date = b.CreatedAt.LocalDateTime;
        var time = Stack(false, 4, Label(date.ToString("MMM d, yyyy"), 13), Label(date.ToString("t"), 12, Muted));
        var actions = BuildActions(b, profile);
        var star = FavoriteButton(b);
        var row = Box(LineUp(Columns, LineUp("Auto,*", star, version), profile, badge, time, actions), "White", new(19, configuration.Value.CompactDensity ? 7 : 14));
        row.BorderThickness = new(0, 1, 0, 0); row.BorderBrush = Color(Line);
        return row;
    }

    StackPanel BuildActions(Build b, StackPanel profile)
    {
        var copy = ActionButton("Copy link", "M9 3 L11 1 L16 1 L19 4 L19 9 L14 14 L10 14 L8 12 L10 10 L12 12 L14 11 L17 8 L17 5 L15 3 L12 3 L10 5 Z M11 17 L9 19 H4 L1 16 V11 L6 6 H10 L12 8 L10 10 L8 8 L6 9 L3 12 V15 L5 17 H8 L10 15 Z");
        copy.IsEnabled = b.ExpoPage != null;
        ToolTip.SetTip(copy, "Copy Expo build page. Expo may require sign-in.");
        copy.Click += async (_, _) => notice.Text = await CopyText(b.ExpoPage?.AbsoluteUri)
            ? $"Copied Expo link for {b.PlatformName} build {b.AppBuildVersion}." : "Could not access the clipboard.";
        var download = ActionButton("Download", "M8 0 H10 V9 L14 5 L16 7 L9 14 L2 7 L4 5 L8 9 Z M0 13 H2 V16 H16 V13 H18 V18 H0 Z", true);
        download.IsEnabled = !offline && b.Available && !downloads.Active(path, b.Id);
        if (downloads.Saved(path, b.Id))
        {
            profile.Children.Add(Label("Saved locally", 11, "#087253"));
            ToolTip.SetTip(download, "Already saved. Download another copy.");
        }
        download.Click += async (_, _) => await Save(b);
        var details = ActionButton("Details + QR");
        ToolTip.SetTip(details, b.InstallHint);
        details.Click += (_, _) => ShowDetails(b, details);
        var actions = Stack(true, 8, details, copy, download);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        return actions;
    }

    Button FavoriteButton(Build b)
    {
        bool favorite = starred.Contains(b.Id);
        var star = new Button { Content = Glyph("M10 0 L13 6.6 L20 7.5 L14.8 12.4 L16.2 20 L10 16.3 L3.8 20 L5.2 12.4 L0 7.5 L7 6.6 Z",
            favorite ? "#D48900" : "#ABBACD", 18), Background = Brushes.Transparent,
            BorderThickness = new(0), Padding = new(5), VerticalAlignment = VerticalAlignment.Center };
        var starLabel = favorite ? "Remove favorite" : "Add favorite";
        Avalonia.Automation.AutomationProperties.SetName(star, starLabel);
        ToolTip.SetTip(star, starLabel);
        star.Click += (_, _) => ToggleFavorite(b);
        return star;
    }

    async Task<string?> PickLocalFile(FilePickerSaveOptions options)
    {
        using var folder = downloads.Folder is { } dir && Directory.Exists(dir)
            ? await StorageProvider.TryGetFolderFromPathAsync(dir) : null;
        options.SuggestedStartLocation = folder;
        using var file = await StorageProvider.SaveFilePickerAsync(options);
        var path = file?.TryGetLocalPath();
        if (file != null && path == null) Message("Choose a local folder.");
        return path;
    }

    async Task Save(Build b)
    {
        if (picking || closing || offline || !b.Available || downloads.Active(path, b.Id)) return;
        var projectPath = path;
        picking = true;
        try
        {
            if (api is ExpoClient && b.ProjectSlug != null && b.ProjectSlug != selected.Slug) return;
            var destination = await pickFile(new()
            {
                Title = "Save build", SuggestedFileName = b.FileName, ShowOverwritePrompt = true
            });
            if (destination == null || lifetime.IsCancellationRequested || projectPath != path) return;
            Message("Adding to downloads…");
            if (!downloads.Enqueue(projectPath, b, destination))
                Message("That build or save location is already in the queue.");
        }
        catch (Exception)
        {
            sessionLog.DownloadStartFailed();
            Message("Cannot start the download. Check the save location.");
        }
        finally { picking = false; }
    }
}
