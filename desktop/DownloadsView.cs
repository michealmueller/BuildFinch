using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace QuantumOps;

partial class MainWindow
{
    readonly TextBlock downloadNotice = Label("", 13, Muted);
    readonly TextBlock folderName = Label("", 13, Muted);
    readonly TextBlock downloadSummary = Label("", 13, Muted);
    readonly StackPanel activeRows = new() { Spacing = 8 };
    readonly StackPanel historyRows = new() { Spacing = 1 };
    readonly Dictionary<DownloadJob, (TextBlock Text, ProgressBar Bar)> meters = [];
    readonly Dictionary<DownloadRecord, string> checks = [];
    readonly Button clearHistory = ActionButton("Clear history");
    bool showingDownloads => current == Section.Downloads;

    void Message(string text)
    {
        notice.Text = downloadNotice.Text = text;
    }

    Control SetupDownloads()
    {
        var page = new DockPanel { Margin = new(30, 20, 30, 0) };
        var limit = Filter(68, "1", "2", "3", "4");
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
        var header = Stack(false, 12, title, settings);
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
            Message(downloads.Warning ?? "History cleared. Saved files are unchanged.");
        };
        ToolTip.SetTip(clearHistory, "Remove this project’s history and checksums. Keep downloaded files.");
        var historyTitle = LineUp("*,Auto", Label("History", 19, Ink, true), clearHistory);
        var list = new StackPanel { Spacing = 14, Children =
            { Label("Queue", 19, Ink, true), activeRows, historyTitle, historyRows } };
        page.Children.Add(new ScrollViewer { Content = list });

        downloads.Finished += record =>
        {
            if (closing) return;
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
            });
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
        folderName.Text = downloads.Folder ?? "Use the system Save As folder";
        ToolTip.SetTip(folderName, folderName.Text);
        var history = downloads.History.Where(r => r.Project == path).ToArray();
        downloadSummary.Text = $"{downloads.Jobs.Count} in queue   ·   {history.Length} in history";
        if (downloads.Warning != null) downloadNotice.Text = downloads.Warning;
        clearHistory.IsEnabled = history.Length != 0;
        meters.Clear();
        activeRows.Children.Clear();
        if (downloads.Jobs.Count == 0)
            activeRows.Children.Add(Box(Label("No active downloads. Choose Download on a build to start.", 14, Muted),
                "White", new(18), 10));
        foreach (var job in downloads.Jobs)
        {
            var prefix = job.Build.ProjectSlug == null ? "" : job.Build.ProjectSlug + "   ·   ";
            var title = Label($"{prefix}{job.Build.PlatformName}  ·  {job.Build.AppVersion} ({job.Build.AppBuildVersion})", 14, Ink, true);
            var statusText = Label("", 13, Muted);
            var bar = new ProgressBar { Height = 5, Maximum = 100, Foreground = Color(Accent) };
            meters[job] = (statusText, bar);
            UpdateProgress(job);
            var pause = ActionButton(job.State == DownloadState.Paused ? "Resume" : "Pause");
            pause.IsEnabled = job.State is DownloadState.Downloading or DownloadState.Paused;
            pause.Click += (_, _) => downloads.TogglePause(job);
            var stop = ActionButton("Cancel");
            stop.Click += (_, _) => downloads.Cancel(job);
            var actions = Stack(true, 8, pause, stop);
            var info = Stack(false, 7, LineUp("*,Auto", title, statusText), bar, Label(job.Destination, 12, Muted));
            activeRows.Children.Add(Box(LineUp("*,Auto", info, actions), "White", new(18, 14), 10));
        }
        historyRows.Children.Clear();
        if (history.Length == 0)
            historyRows.Children.Add(Box(Label("Completed, canceled and failed downloads will appear here.", 14, Muted),
                "White", new(18), 10));
        foreach (var entry in history) historyRows.Children.Add(HistoryRow(entry));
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
            var statusText = !exists ? "File missing" : checks.GetValueOrDefault(entry) ??
                (result.ServerChecked ? "API and file matched at download" : "Local checksum recorded");
            var verified = Label($"{TransferProgress.Size(result.Bytes)}   ·   {statusText}", 13,
                !exists || statusText is "Checksum mismatch" or "Cannot read file" ? "#AC3041" : "#087253", true);
            info.Children.Add(verified);
            info.Children.Add(new SelectableTextBlock { Text = $"SHA-256   {result.Sha256}", FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Muted) });
            var verify = ActionButton("Verify");
            verify.IsEnabled = exists && statusText != "Checking SHA-256…";
            verify.Click += async (_, _) =>
            {
                checks[entry] = "Checking SHA-256…";
                verify.IsEnabled = false;
                verified.Text = checks[entry];
                try
                {
                    var status = await entry.Verify(lifetime.Token);
                    if (downloads.History.Contains(entry)) checks[entry] = status;
                    if (showingDownloads) DrawDownloads();
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            };
            actions.Children.Add(verify);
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
            actions.Children.Add(folder);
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
