using Avalonia.Automation;
using Avalonia.Controls;

namespace BuildFinch;

enum LocalCategory { Catalogs, Notifications, Downloads, Monitoring, Preferences, Updates, Logs }

static class PrivacyStorage
{
    // Inventory known files only. Never descend into user-chosen download or export locations.
    static IEnumerable<(FileInfo File, LocalCategory Category)> Files(string root)
    {
        var home = new DirectoryInfo(root);
        if (!home.Exists) yield break;
        static void Check(FileSystemInfo item)
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked storage cannot be inspected.");
        }
        Check(home);
        IEnumerable<(FileInfo, LocalCategory)> Project(DirectoryInfo folder)
        {
            foreach (var item in folder.EnumerateFiles())
            {
                LocalCategory? category = item.Name switch
                {
                    "catalog.json" => LocalCategory.Catalogs,
                    "activity.json" => LocalCategory.Notifications,
                    "filters.json" or "release-reviews.json" or "release-target.json" or "build-automation.json" => LocalCategory.Preferences,
                    _ => null
                };
                if (category != null)
                {
                    Check(item);
                    yield return (item, category.Value);
                }
            }
        }
        foreach (var item in Project(home)) yield return item;
        foreach (var file in DiagnosticLog.Files(root)) yield return (file, LocalCategory.Logs);
        foreach (var item in home.EnumerateFiles())
        {
            LocalCategory? category = item.Name switch
            {
                "downloads.json" => LocalCategory.Downloads,
                "service-monitor.json" or "domain-watches.json" => LocalCategory.Monitoring,
                "dashboard.json" or "session-mode.json" or "diagnostic-sharing.json" => LocalCategory.Preferences,
                "settings.json" or "projects.json" or "default-project.json" or "legacy-project.json" or
                    "budgets.json" or "notifications.json" => LocalCategory.Preferences,
                "update-policy.json" or "update-journal.json" or "update-history.json" or
                    "update-source.json" => LocalCategory.Updates,
                _ => null
            };
            if (category != null)
            {
                Check(item);
                yield return (item, category.Value);
            }
        }
        foreach (var folder in home.EnumerateDirectories())
        {
            if (folder.Name is not ("projects" or "favorites" or "updates")) continue;
            Check(folder);
            if (folder.Name == "projects")
            {
                foreach (var child in folder.EnumerateDirectories())
                {
                    if (!Guid.TryParseExact(child.Name, "D", out _)) continue;
                    Check(child);
                    foreach (var item in Project(child)) yield return item;
                }
            }
            else
            {
                var items = folder.Name == "favorites" ? folder.EnumerateFiles("*.json") :
                    folder.EnumerateFiles("BuildFinch-*");
                foreach (var item in items)
                {
                    Check(item);
                    yield return (item, folder.Name == "favorites" ? LocalCategory.Preferences : LocalCategory.Updates);
                }
            }
        }
    }

    public static Dictionary<LocalCategory, long> Measure(string root) =>
        Files(root).GroupBy(pair => pair.Category).ToDictionary(g => g.Key, g => g.Sum(pair => pair.File.Length));

    public static string[] Breakdown(string root) => Files(root)
        .GroupBy(x => x.Category == LocalCategory.Updates ? "Update files" :
            x.Category == LocalCategory.Logs ? "Diagnostic logs" :
            x.File.Directory?.Name == "favorites" ? "Favorites" : x.File.Name)
        .OrderByDescending(g => g.Sum(f => f.File.Length))
        .Select(g => $"{g.Key} · {g.Count()} files · {TransferProgress.Size(g.Sum(x => x.File.Length))}").ToArray();

    public static void Clear(string root, LocalCategory category)
    {
        if (category is not (LocalCategory.Catalogs or LocalCategory.Notifications))
            throw new ArgumentOutOfRangeException(nameof(category));
        if (PrivateSession.Enabled)
        {
            PrivateSession.Clear(category == LocalCategory.Catalogs ? "catalog.json" : "activity.json");
            return;
        }
        foreach (var item in Files(root).Where(item => item.Category == category).ToArray()) item.File.Delete();
    }
}

partial class MainWindow
{
    void ShowPrivacy(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var list = new StackPanel { Spacing = 7 };
        var message = Description("");
        var clearAll = ActionButton("Clear histories and cache");
        var confirm = ActionButton("Confirm cleanup", primary: true);
        var cancel = ActionButton("Cancel");
        var confirmation = Stack(true, 8, cancel, confirm);
        confirmation.IsVisible = false;
        var root = configuration.Folder;
        (LocalCategory Category, string Title, string Detail)[] rows =
        [
            (LocalCategory.Catalogs, "Offline catalogs", "Cached builds across projects. Future refreshes can cache them again."),
            (LocalCategory.Notifications, "Notification history", "Saved alerts across projects. Notification rules stay in place."),
            (LocalCategory.Downloads, "Download history", "Paths and checksums across projects. Keep files and folder preferences."),
            (LocalCategory.Monitoring, "Service readings", "Clear samples, incidents and domain history. Keep monitored targets and schedules."),
            (LocalCategory.Logs, "Diagnostic logs", "Clear recent app events and private installer traces. Update history and exported files stay in place."),
            (LocalCategory.Preferences, "Settings and projects", "Preferences, projects, favorites, filters, release reviews and budgets."),
            (LocalCategory.Updates, "Software updates", "Update settings, history and cached installers.")
        ];
        LocalCategory[] pending = [];
        var scroll = new ScrollViewer();
        void Ask(LocalCategory[] selection)
        {
            pending = selection;
            message.IsVisible = true;
            message.Foreground = Color("#98362D");
            message.Text = PrivateSession.Enabled ? "Clear the selected session records? The saved profile stays unchanged." : selection.Length == 1
                ? $"Clear {rows.Single(r => r.Category == selection[0]).Title.ToLowerInvariant()} across this device’s BuildFinch profile? This cannot be undone."
                : "Clear offline catalogs, notifications, download history, service readings and diagnostic logs across all projects? This cannot be undone.";
            confirmation.IsVisible = true;
            list.IsEnabled = clearAll.IsVisible = false;
            cancel.Focus();
        }
        void Draw()
        {
            message.IsVisible = !string.IsNullOrEmpty(message.Text);
            confirmation.IsVisible = false;
            list.IsEnabled = clearAll.IsVisible = true;
            list.Children.Clear();
            list.Children.Add(PrivacyOptions());
            Dictionary<LocalCategory, long> usage;
            try { usage = PrivacyStorage.Measure(root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                message.IsVisible = true;
                message.Foreground = Color("#AC3041");
                message.Text = "Cannot inspect all profile files. Check permissions and linked folders.";
                clearAll.IsEnabled = false;
                return;
            }
            clearAll.IsEnabled = true;
            try
            {
                var files = PrivacyStorage.Breakdown(root);
                if (files.Length > 0) list.Children.Add(FindingsGroup("Storage by file type",
                    Description(string.Join("\n", files)), false));
            }
            catch (IOException) { list.Children.Add(Description("Storage details unavailable.")); }
            catch (UnauthorizedAccessException) { list.Children.Add(Description("Storage details unavailable.")); }
            list.Children.Add(Label($"Total tracked storage · {TransferProgress.Size(usage.Values.Sum())}", 15, Ink, true));
            foreach (var (category, title, detail) in rows)
            {
                var action = ActionButton("Clear");
                AutomationProperties.SetName(action, $"Clear {title.ToLowerInvariant()}");
                action.Click += (_, _) => Ask([category]);
                var retained = category is LocalCategory.Preferences or LocalCategory.Updates;
                var size = Label(TransferProgress.Size(usage.GetValueOrDefault(category)), 13, Accent, true);
                list.Children.Add(Box(LineUp("*,Auto,Auto", Stack(false, 3, Label(title, 15, Ink, true),
                    Description(detail)), size, retained ? Label("Kept", 13, Muted) : action), "#F8FAFD", new(12, 8), 8));
            }
        }
        clearAll.Click += (_, _) => Ask([LocalCategory.Catalogs, LocalCategory.Notifications,
            LocalCategory.Downloads, LocalCategory.Monitoring, LocalCategory.Logs]);
        cancel.Click += (_, _) => { message.Text = ""; Draw(); clearAll.Focus(); };
        confirm.Click += (_, _) =>
        {
            if (pending.Contains(LocalCategory.Downloads) && downloads.Jobs.Count != 0 ||
                pending.Contains(LocalCategory.Monitoring) && (monitor.Checking || watches.Busy) ||
                pending.Contains(LocalCategory.Catalogs) && busy)
            {
                message.Text = "Cleanup paused. Cancel and try again after the current refresh, transfer or service check finishes.";
                return;
            }
            var failed = new List<string>();
            foreach (var category in pending)
            {
                bool success = true;
                try
                {
                    switch (category)
                    {
                        case LocalCategory.Logs:
                            sessionLog.Clear();
                            UpdateDiagnostics();
                            break;
                        case LocalCategory.Catalogs:
                            PrivacyStorage.Clear(root, category);
                            break;
                        case LocalCategory.Notifications:
                            foreach (var feed in feeds.Values.Append(activity).Distinct()) feed.ForgetHistory();
                            PrivacyStorage.Clear(root, category);
                            DrawActivity();
                            UpdateNavigation();
                            break;
                        case LocalCategory.Downloads:
                            checks.Clear();
                            if (downloads.History.Count > 0) downloads.ClearHistory();
                            success = downloads.Warning == null;
                            break;
                        case LocalCategory.Monitoring:
                            registrationDates.Clear();
                            success = monitor.ClearReadings() & watches.Clear();
                            break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { success = false; }
                if (!success) failed.Add(rows.Single(r => r.Category == category).Title);
            }
            message.Foreground = Color(failed.Count == 0 ? "#087253" : "#AC3041");
            message.Text = failed.Count == 0 ? "Selected records cleared. Downloaded files are unchanged."
                : "Could not fully clear " + string.Join(", ", failed) + ". Check local storage.";
            Draw();
            clearAll.Focus();
        };
        Draw();
        var title = Stack(false, 12, LineUp("*,Auto", Label("Privacy Center", 23, Ink, true), close),
            Description(PrivateSession.Enabled ? "Session only. Sizes show the saved profile. Cleanup affects only session data." :
                "Sizes cover local app files. Cleanup keeps settings, credentials, downloads and exports."));
        scroll.Content = Stack(false, 10, list,
            Description("DNS and HTTPS checks may contact external services. Monitored domains retain statuses, dates and record fingerprints. Clear service readings to remove samples."),
            Description(PrivateSession.Enabled ? "Forget token closes this session. To remove a saved Expo credential, switch back to normal mode first." :
                "In Settings, Forget token removes the saved Expo credential, recent and default projects and offline catalogs. It closes the app and keeps histories and favorites."));
        var footer = Stack(false, 10, message, clearAll, confirmation);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12,
            Children = { title, scroll, footer } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        ShowOverlay(layout, close, from, 710);
    }
}
