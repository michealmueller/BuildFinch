using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace BuildFinch;

partial class MainWindow
{
    readonly TextBlock downloadNotice = Label("", 13, Muted);
    readonly TextBlock folderName = Label("", 13, Muted);
    readonly TextBlock downloadSummary = Label("", 13, Muted);
    readonly StackPanel activeRows = new() { Spacing = 8 };
    readonly StackPanel historyRows = new() { Spacing = 1 };
    readonly Dictionary<DownloadJob, (TextBlock Text, ProgressBar Bar)> meters = [];
    sealed class FileCheck(FileInfo file)
    {
        readonly long length = file.Length;
        readonly DateTime modified = file.LastWriteTimeUtc;
        public string? Result { get; set; }
        public DateTime CheckedAt { get; set; }
        public bool Matches(FileInfo current) =>
            current.Exists && current.Length == length && current.LastWriteTimeUtc == modified;
    }
    readonly Dictionary<DownloadRecord, FileCheck> checks = [];
    readonly Button retryFailed = ActionButton("Retry failed");
    DownloadRecord[] retrySelection = [];
    readonly Button clearHistory = ActionButton("Clear history");
    readonly TextBox historySearch = new() { Watermark = "Search files, versions or builds", MaxLength = 160 };
    readonly ComboBox historyStatus = Filter(148, "All statuses", "Completed", "Failed", "Canceled");
    readonly Button resetHistoryFilter = ActionButton("Reset");
    string? historyProject;
    bool showingDownloads => current == Section.Downloads;

    void Message(string text, bool success = false)
    {
        downloadNotice.Foreground = Color(success ? "#087253" : Muted);
        notice.Text = downloadNotice.Text = text;
    }

    readonly Button automation = ActionButton("Automation");
    readonly TextBlock automationStatus = Description("");

    void UpdateAutomationStatus()
    {
        automation.IsEnabled = !ProjectDenied && !sessionOnly && !PrivateSession.Enabled && path.Length > 0;
        var file = automation.IsEnabled ? AutomationFile() : null;
        var rule = file?.Read();
        var state = file == null ? "Unavailable in this session" :
            file.Warning != null || rule?.Valid == false ? "Check saved settings" :
            rule?.Enabled != true ? "Off" :
            offline ? "Paused while offline" : rule.Folder != downloads.Folder || !Directory.Exists(rule.Folder)
                ? "Paused · Check your download folder" : $"{rule.Platform} · {rule.Environment}";
        automationStatus.Text = "Automatic downloads · " + state;
    }

    Control SetupDownloads()
    {
        var page = new DockPanel { Margin = new(30, 20, 30, 0) };
        var limit = Filter(68, "1", "2", "3", "4");
        AutomationProperties.SetName(limit, "Parallel downloads");
        limit.SelectedIndex = downloads.Limit - 1;
        refreshLimit = () => limit.SelectedIndex = downloads.Limit - 1;
        limit.SelectionChanged += (_, _) =>
        {
            if (!restoring && limit.SelectedIndex >= 0) downloads.Configure(limit.SelectedIndex + 1, downloads.Folder);
        };
        var choose = ActionButton("Choose folder");
        choose.Click += async (_, _) =>
        {
            try
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Default download folder" });
                using var folder = folders.FirstOrDefault();
                if (folder?.TryGetLocalPath() is { } selected) downloads.Configure(downloads.Limit, selected);
            }
            catch { Message("Could not choose that folder."); }
        };
        var title = LineUp("Auto,*,Auto,Auto", Label("Downloads", 29, Ink, true), downloadSummary,
            Label("Parallel downloads", 13, Muted), limit);
        var settings = LineUp("Auto,*,Auto", Label("Save location", 13, Ink, true), folderName, choose);
        automation.Click += (_, _) => AutomationOptions(automation);
        var header = Stack(false, 10, title, settings, LineUp("*,Auto", automationStatus, automation));
        header.Margin = new(0, 0, 0, 16);
        DockPanel.SetDock(header, Dock.Top);
        downloadNotice.Height = 48;
        DockPanel.SetDock(downloadNotice, Dock.Bottom);
        page.Children.Add(header);
        page.Children.Add(downloadNotice);
        clearHistory.Click += (_, _) =>
        {
            checks.Clear();
            downloads.ClearHistory(path);
            Message(downloads.Warning ?? "History cleared. Saved files are unchanged.", downloads.Warning == null);
        };
        ToolTip.SetTip(clearHistory, "Reset filters before clearing this project’s history and checksums. Saved files stay on disk.");
        AutomationProperties.SetName(historySearch, "Search download history");
        AutomationProperties.SetName(historyStatus, "Download status");
        ToolTip.SetTip(resetHistoryFilter, "Show all downloads for this project.");
        historySearch.TextChanged += (_, _) => { if (showingDownloads) DrawHistory(); };
        historyStatus.SelectionChanged += (_, _) => { if (showingDownloads) DrawHistory(); };
        resetHistoryFilter.Click += (_, _) =>
        {
            historySearch.Clear();
            historyStatus.SelectedIndex = 0;
            historySearch.Focus();
        };
        var filters = LineUp("*,Auto,Auto", historySearch, historyStatus, resetHistoryFilter);
        retryFailed.Click += async (_, _) =>
        {
            if (picking || offline || closing || retrySelection.Length == 0) return;
            var project = path;
            var selection = retrySelection;
            picking = true;
            try
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new()
                    { Title = $"Retry {selection.Length} failed downloads · existing files will be skipped" });
                using var folder = folders.FirstOrDefault();
                if (folder?.TryGetLocalPath() is not { } destination || path != project || offline || closing) return;
                int count = downloads.RetryFailed(project, destination, selection, api is ExpoClient ? selected.Slug : null);
                Message($"{count} queued · {selection.Length - count} skipped. Existing files are kept.");
            }
            catch (Exception) { Message("Could not retry downloads. Check the destination folder."); }
            finally { picking = false; }
        };
        ToolTip.SetTip(retryFailed, "Choose a folder for matching builds whose latest attempt failed. Existing files are skipped.");
        var historyTitle = LineUp("*,Auto,Auto", Label("History", 19, Ink, true), retryFailed, clearHistory);
        var list = new StackPanel { Spacing = 14, Children =
            { Label("Queue", 19, Ink, true), activeRows, historyTitle, filters, historyRows } };
        page.Children.Add(new ScrollViewer { Content = list });

        downloads.Finished += record =>
        {
            if (closing) return;
            if (record.State == DownloadState.Completed)
                foreach (var entry in checks.Keys.Where(e => !downloads.History.Contains(e) ||
                    string.Equals(e.Destination, record.Destination, StringComparison.OrdinalIgnoreCase)).ToArray())
                    checks.Remove(entry);
            sessionLog.Download(record);
            if (current == Section.Settings) UpdateDiagnostics();
            if (record.Project == path)
            {
                if (activity.Download(record, preferences.Value) is { } item) Publish([item]);
            }
            else if (feeds.TryGetValue(record.Project, out var origin))
                origin.Download(record, preferences.Value);
        };
        downloads.Finished += r =>
        {
            if (r.Project != path) return;
            Message(r.State switch
            {
                DownloadState.Completed => $"Saved {Path.GetFileName(r.Destination)}   ·   SHA-256 checked",
                DownloadState.Canceled => "Download canceled.",
                _ => "Download failed. " + r.Error
            }, r.State == DownloadState.Completed);
        };
        downloads.Changed += () =>
        {
            if (closing)
            {
                if (downloads.Jobs.Count == 0) Dispatcher.UIThread.Post(Close);
                return;
            }
            var n = downloads.Jobs.Count;
            cancel.IsVisible = n == 1;
            UpdateNavigation();
            if (n > 1) notice.Text = $"{n} transfers   ·   Manage in Downloads";
            if (n == 1) UpdateProgress(downloads.Jobs[0]);
            if (showingDownloads) DrawDownloads();
            else if (current == Section.Dashboard) DrawDashboard();
            else Render(true);
        };
        downloads.Advanced += UpdateProgress;
        return page;
    }

    void UpdateProgress(DownloadJob job)
    {
        var text = job.State switch
        {
            DownloadState.Paused => "Paused",
            DownloadState.Queued => "Queued",
            DownloadState.Checking => "Checking SHA-256…",
            _ => job.Progress?.Display ?? "Starting download…"
        };
        if (downloads.Jobs.Count == 1) notice.Text = $"Build {job.Build.AppBuildVersion}   ·   {text}";
        if (!meters.TryGetValue(job, out var meter)) return;
        meter.Text.Text = text;
        meter.Bar.IsIndeterminate = job.Progress?.Percent == null && job.State == DownloadState.Downloading;
        meter.Bar.Value = job.Progress?.Percent ?? 0;
    }

    void DrawDownloads()
    {
        UpdateAutomationStatus();
        folderName.Text = downloads.Folder ?? "Use the system Save As folder";
        ToolTip.SetTip(folderName, folderName.Text);
        if (historyProject != path)
        {
            historyProject = path;
            historySearch.Clear();
            historyStatus.SelectedIndex = 0;
        }
        if (downloads.Warning != null)
        {
            downloadNotice.Foreground = Color("#AC3041");
            downloadNotice.Text = downloads.Warning;
        }
        meters.Clear();
        activeRows.Children.Clear();
        if (downloads.Jobs.Count == 0)
            activeRows.Children.Add(Box(Description("No active downloads. Choose Download in Builds or retry failed transfers below."),
                "White", new(18), 10));
        foreach (var job in downloads.Jobs)
        {
            var prefix = job.Build.ProjectSlug == null ? "" : job.Build.ProjectSlug + "   ·   ";
            var title = Label($"{prefix}{job.Build.PlatformName}  ·  {job.Build.AppVersion} ({job.Build.AppBuildVersion})", 14, Ink, true);
            var statusText = Label("", 13, Muted);
            var bar = new ProgressBar { Height = 5, Maximum = 100, Foreground = Color(Palette.Mint) };
            meters[job] = (statusText, bar);
            UpdateProgress(job);
            var pause = ActionButton(job.State == DownloadState.Paused ? "Resume" : "Pause");
            pause.IsEnabled = job.State is DownloadState.Downloading or DownloadState.Paused;
            pause.Click += (_, _) => downloads.TogglePause(job);
            var stop = ActionButton("Cancel");
            stop.Click += (_, _) => downloads.Cancel(job);
            var actions = Stack(true, 8, pause, stop);
            var info = Stack(false, 7, title, bar, statusText, Label(job.Destination, 12, Muted));
            activeRows.Children.Add(Box(LineUp("*,Auto", info, actions), "White", new(18, 14), 10));
        }
        DrawHistory();
    }

    void DrawHistory()
    {
        var query = historySearch.Text?.Trim() ?? "";
        var filtered = historyStatus.SelectedIndex > 0 || query.Length > 0;
        var history = downloads.History.Where(r => r.Project == path).ToArray();
        var selectedStatus = historyStatus.SelectedItem as string;
        var visible = history.Where(r =>
            (historyStatus.SelectedIndex <= 0 || r.State.ToString() == selectedStatus) &&
            $"{r.Destination} {r.Platform} {r.FileType} {r.Version} {r.Number} {r.BuildId} {r.Profile}"
                .Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        retrySelection = downloads.Failed(path).Intersect(visible).ToArray();
        retryFailed.IsEnabled = !offline && retrySelection.Length > 0;
        resetHistoryFilter.IsEnabled = filtered;
        clearHistory.IsEnabled = !filtered && history.Length > 0;
        var matches = filtered ? $"{visible.Length} of " : "";
        downloadSummary.Text = $"{downloads.Jobs.Count} in queue   ·   {matches}{history.Length} in history";
        historyRows.Children.Clear();
        if (visible.Length == 0)
            historyRows.Children.Add(Box(Description(filtered ? "No matching downloads. Reset the filters to see all history." :
                "Completed, canceled and failed downloads will appear here."), "White", new(18), 10));
        foreach (var entry in visible) historyRows.Children.Add(HistoryRow(entry));
    }

    Control HistoryRow(DownloadRecord entry)
    {
        var actions = Stack(true, 8);
        var title = Label($"{entry.Platform}  ·  {entry.Version} ({entry.Number})   ·   {entry.FileType.ToUpperInvariant()}", 14, Ink, true);
        var when = Label(entry.Finished.ToLocalTime().ToString("g"), 12, Muted);
        var name = Label(entry.Destination, 12, Muted);
        ToolTip.SetTip(name, entry.Destination);
        var info = Stack(false, 5, LineUp("*,Auto", title, when), name);
        if (entry.Result is { } result)
        {
            bool exists = File.Exists(entry.Destination);
            var check = checks.GetValueOrDefault(entry);
            if (check != null && (!exists || !check.Matches(new FileInfo(entry.Destination))))
            {
                checks.Remove(entry);
                check = null;
            }
            var statusText = !exists ? "File missing or moved" : check == null ? "Local checksum recorded" :
                check.Result ?? "Checking SHA-256…";
            var checkedAt = check?.Result == null ? "" : $"   ·   Checked {check.CheckedAt:g}";
            var verified = Label($"{TransferProgress.Size(result.Bytes)}   ·   {statusText}{checkedAt}", 13,
                !exists || statusText is "Checksum mismatch" or "Cannot read file" ? "#AC3041" : "#087253", true);
            info.Children.Add(verified);
            var copy = ActionButton("Copy SHA-256");
            ToolTip.SetTip(copy, "Copy the original checksum recorded when this file was downloaded.");
            copy.Click += async (_, _) => Message(await CopyText(result.Sha256) ? "SHA-256 copied." : "Clipboard unavailable.");
            info.Children.Add(LineUp("*,Auto", new SelectableTextBlock { Text = $"SHA-256   {result.Sha256}", FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Muted) }, copy));
            var verify = ActionButton("Verify");
            verify.IsEnabled = exists && statusText != "Checking SHA-256…";
            verify.Click += async (_, _) =>
            {
                var current = new FileInfo(entry.Destination);
                if (!current.Exists) { DrawDownloads(); return; }
                // Completion updates only this attempt. A replacement can evict it while hashing.
                var attempt = checks[entry] = new FileCheck(current);
                verify.IsEnabled = false;
                verified.Text = "Checking SHA-256…";
                try
                {
                    attempt.Result = await entry.Verify(lifetime.Token);
                    attempt.CheckedAt = DateTime.Now;
                    if (showingDownloads) DrawDownloads();
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            };
            if (exists) actions.Children.Add(verify);
            else
            {
                var locate = ActionButton("Locate file");
                locate.Click += async (_, _) =>
                {
                    locate.IsEnabled = false;
                    try
                    {
                        using var chosen = (await StorageProvider.OpenFilePickerAsync(new()
                            { Title = "Locate the original file to verify its checksum" })).FirstOrDefault();
                        if (chosen?.TryGetLocalPath() is not { } saved || path != entry.Project) return;
                        Message("Checking SHA-256…");
                        var outcome = await downloads.Locate(entry, saved, lifetime.Token);
                        if (path == entry.Project) Message(outcome);
                    }
                    catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                    catch (Exception) { Message("Could not verify that file."); }
                    finally { locate.IsEnabled = true; }
                };
                actions.Children.Add(locate);
            }
            var folder = ActionButton("Open folder");
            folder.Click += async (_, _) =>
            {
                try
                {
                    var dir = new DirectoryInfo(Path.GetDirectoryName(entry.Destination)!);
                    if (dir.Exists && await Launcher.LaunchDirectoryInfoAsync(dir)) return;
                }
                catch (Exception) { }
                Message("Cannot open the containing folder.");
            };
            if (exists) actions.Children.Add(folder);
        }
        else info.Children.Add(Label(entry.Error ?? entry.State.ToString(), 13,
            entry.State == DownloadState.Failed ? "#AC3041" : Muted, true));

        var retry = ActionButton(entry.Result == null ? "Retry" : "Download again");
        retry.IsEnabled = !offline && path == entry.Project && !downloads.Active(path, entry.BuildId);
        retry.Click += async (_, _) =>
        {
            if (path != entry.Project) return;
            var build = entry.RetryBuild();
            await Save(api is ExpoClient ? build with { ProjectSlug = selected.Slug } : build);
        };
        actions.Children.Add(retry);
        return Box(LineUp("*,Auto", info, actions), "White", new(18, 14), 6);
    }
}
