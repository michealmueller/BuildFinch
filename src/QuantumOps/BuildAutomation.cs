using Avalonia.Controls;

namespace QuantumOps;

record BuildAutomation(bool Enabled = false, string Platform = "Any platform", string Environment = "Production",
    int Days = 0, string? Folder = null)
{
    public static readonly int[] Limits = [0, 7, 30, 90];
    public bool Valid => AlertRule.Platforms.Contains(Platform) && AlertSettings.Environments.Contains(Environment)
        && Limits.Contains(Days) && (!Enabled || Folder != null && Path.IsPathFullyQualified(Folder));
    public bool Accepts(Build build) => Enabled && Valid && build.Available &&
        build.FileType is "apk" or "aab" or "ipa" or "zip" or "tar.gz" && build.EnvironmentName == Environment &&
        (Platform == AlertRule.AnyPlatform || build.PlatformName == Platform);

    public static IEnumerable<Build> Completions(IEnumerable<Build> incoming, IEnumerable<Build> previous,
        bool hadSnapshot = false, Func<string, bool>? wasRunning = null, Func<Build, bool>? isUnseen = null)
    {
        var known = previous.DistinctBy(b => b.Id).ToDictionary(b => b.Id);
        if (known.Count == 0 && !hadSnapshot) yield break;
        var newest = known.Count == 0 ? DateTimeOffset.MinValue : known.Values.Max(b => b.CreatedAt);
        foreach (var b in incoming.DistinctBy(b => b.Id))
            if (b.Available && (known.TryGetValue(b.Id, out var prior) ?
                ActivityFeed.Running(prior.Status) : wasRunning?.Invoke(b.Id) == true ||
                b.CreatedAt >= newest && (isUnseen?.Invoke(b) ?? true))) yield return b;
    }

    public bool Eligible(DownloadRecord record, string project, DateTimeOffset now) =>
        Days > 0 && Limits.Contains(Days) && record.Automatic && record.Result != null &&
        record.State == DownloadState.Completed && record.Project == project &&
        record.Finished <= now.AddDays(-Days) && Folder != null &&
        Path.GetDirectoryName(record.Destination) == Folder &&
        record.Destination.EndsWith("." + record.FileType, StringComparison.Ordinal);
}

partial class MainWindow
{
    LocalFile<BuildAutomation> AutomationFile() => new(api is ExpoClient ? projects.Folder(selected.Id) :
        configuration.Folder, "build-automation.json");

    void QueueAutomatic(Build[] candidates)
    {
        if (candidates.Length == 0 || sessionOnly || PrivateSession.Enabled || ProjectDenied) return;
        var rule = AutomationFile().Read();
        if (rule is not { Enabled: true, Valid: true } || rule.Folder != downloads.Folder ||
            !Directory.Exists(rule.Folder)) return;
        foreach (var build in candidates.Where(rule.Accepts))
        {
            if (downloads.Active(path, build.Id) || downloads.Saved(path, build.Id)) continue;
            var package = api is ExpoClient ? build with { ProjectSlug = selected.Slug } : build;
            var file = Path.Combine(rule.Folder!, package.FileName);
            if (!Path.Exists(file)) downloads.Enqueue(path, package, file, overwrite: false, automatic: true);
        }
    }

    void AutomationOptions(Button from)
    {
        var scope = path;
        var file = AutomationFile();
        var rule = file.Read() ?? new();
        if (file.Warning != null || !rule.Valid)
        {
            Message("Cannot read automation settings. Check your local profile.");
            return;
        }
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var enable = new CheckBox { Content = "Download newly finished builds automatically", IsChecked = rule.Enabled };
        var os = Filter(175, AlertRule.Platforms);
        os.SelectedItem = rule.Platform;
        var environment = Filter(175, AlertSettings.Environments);
        environment.SelectedItem = rule.Environment;
        var retention = Filter(175, "Keep all", "7 days", "30 days", "90 days");
        retention.SelectedIndex = Array.IndexOf(BuildAutomation.Limits, rule.Days);
        Avalonia.Automation.AutomationProperties.SetName(os, "Automatic download platform");
        Avalonia.Automation.AutomationProperties.SetName(environment, "Automatic download environment");
        Avalonia.Automation.AutomationProperties.SetName(retention, "Review files older than");
        var save = ActionButton("Save automation", primary: true);
        var alerts = ActionButton("Notification rules");
        alerts.Click += (_, _) => { HideDetails(); navigate(Section.Notifications); };
        var feedback = Description("");
        var expired = Stack(false, 6);
        bool Latest(DownloadRecord item) => downloads.History.FirstOrDefault(r =>
            string.Equals(r.Destination, item.Destination, StringComparison.OrdinalIgnoreCase)) == item;
        bool Regular(DownloadRecord item) => File.Exists(item.Destination) &&
            !File.GetAttributes(item.Destination).HasFlag(FileAttributes.ReparsePoint) &&
            !File.GetAttributes(rule.Folder!).HasFlag(FileAttributes.ReparsePoint);
        void ListExpired()
        {
            expired.Children.Clear();
            if (rule.Days == 0) return;
            var items = downloads.History.Where(r => rule.Eligible(r, scope, DateTimeOffset.UtcNow)
                && Latest(r) && File.Exists(r.Destination)).ToArray();
            expired.Children.Add(Description($"{items.Length} older automatic downloads. Removal is permanent. Only unchanged files can be removed."));
            foreach (var item in items)
            {
                var remove = ActionButton("Remove file");
                var confirm = false;
                remove.Click += async (_, _) =>
                {
                    if (!confirm)
                    {
                        confirm = true;
                        remove.Content = "Confirm removal";
                        Avalonia.Automation.AutomationProperties.SetName(remove, "Confirm removal");
                        return;
                    }
                    remove.IsEnabled = false;
                    try
                    {
                        if (Regular(item) && await item.Verify(lifetime.Token) == "SHA-256 matches" && scope == path &&
                            rule.Eligible(item, scope, DateTimeOffset.UtcNow) && Latest(item) &&
                            !downloads.Jobs.Any(j => string.Equals(j.Destination, item.Destination, StringComparison.OrdinalIgnoreCase)) &&
                            Regular(item) && !lifetime.IsCancellationRequested)
                        {
                            File.Delete(item.Destination);
                            feedback.Text = "Removed the verified file. Download history remains.";
                        }
                        else feedback.Text = "Skipped a missing, changed or busy file.";
                    }
                    catch (Exception) { feedback.Text = "Could not verify or remove this file."; }
                    ListExpired();
                };
                expired.Children.Add(LineUp("*,Auto", Description(item.Destination), remove));
            }
        }
        ListExpired();
        save.Click += (_, _) =>
        {
            if (scope != path || ProjectDenied || retention.SelectedIndex < 0) return;
            if (enable.IsChecked == true && !Directory.Exists(downloads.Folder))
            {
                feedback.Text = "Choose an existing default folder in Downloads first.";
                return;
            }
            var next = new BuildAutomation(enable.IsChecked == true, (string)os.SelectedItem!,
                (string)environment.SelectedItem!, BuildAutomation.Limits[retention.SelectedIndex],
                enable.IsChecked == true ? downloads.Folder : rule.Folder);
            if (!next.Valid || !file.Save(next)) { feedback.Text = "Could not save automation."; return; }
            rule = next;
            UpdateAutomationStatus();
            feedback.Text = "Saved for the current project.";
            ListExpired();
        };
        var panel = Stack(false, 10, LineUp("*,Auto", Label("Build automation", 22, Ink, true), close),
            Description("Applies to new completions seen on refresh while this project is open. Existing files are never replaced. Configure refresh and alerts in Notifications."),
            Description("Default folder · " + (downloads.Folder ?? "Not set")), enable,
            LineUp("*,Auto", Label("Platform"), os), LineUp("*,Auto", Label("Environment"), environment),
            LineUp("*,Auto", Label("Review files older than"), retention),
            Description("Changing the default folder pauses automatic downloads until you save again. Cleanup uses recorded downloads in the saved folder and requires confirmation per file."),
            Stack(true, 8, save, alerts), feedback, expired);
        ShowOverlay(new ScrollViewer { Content = panel }, close, from, 680);
    }
}
