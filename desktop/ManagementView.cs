using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace QuantumOps;

partial class MainWindow
{
    readonly Diagnostics sessionLog = new();
    readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromDays(1) };
    readonly UpdateClient updates = new();
    readonly LocalFile<string> sourceFile;
    readonly Func<Task<string?>> openBackup;
    string updateSource;
    UpdateResult update = new(UpdateState.Unconfigured);
    Action? displayUpdate;
    Action refreshAlerts = null!;
    Action refreshLimit = null!;
    bool restoring;

    static TextBlock Description(string text) => new()
    {
        Text = text, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21
    };

    void ScheduleUpdates(bool checkNow)
    {
        updateTimer.Stop();
        if (lifetime.IsCancellationRequested || !configuration.Value.AutoUpdates || updateSource.Length == 0) return;
        updateTimer.Start();
        if (checkNow) _ = CheckUpdates();
    }

    async Task CheckUpdates()
    {
        if (update.State == UpdateState.Checking || lifetime.IsCancellationRequested) return;
        update = new(UpdateState.Checking);
        displayUpdate?.Invoke();
        try
        {
            var result = await updates.Check(updateSource, UpdateClient.Platform, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            update = result;
            sessionLog.Update(result.State);
            UpdateNavigation();
            displayUpdate?.Invoke();
            UpdateDiagnostics();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    Control UpdatePanel()
    {
        var source = new TextBox { Text = updateSource, Watermark = "HTTPS address or shared folder", MaxLength = 2048 };
        var browse = ActionButton("Browse");
        var checkNow = ActionButton("Save & check", primary: true);
        var get = ActionButton("Get update");
        var status = Description("");
        var auto = new CheckBox { Content = "Check at startup and daily", IsChecked = configuration.Value.AutoUpdates };
        auto.IsCheckedChanged += (_, _) =>
        {
            configuration.Save(configuration.Value with { AutoUpdates = auto.IsChecked == true });
            ScheduleUpdates(true);
            if (configuration.Warning != null) status.Text = configuration.Warning;
        };
        browse.Click += async (_, _) =>
        {
            try
            {
                using var folder = (await StorageProvider.OpenFolderPickerAsync(new() { Title = "Release folder" })).FirstOrDefault();
                if (folder?.TryGetLocalPath() is { } selected) source.Text = selected;
            }
            catch { status.Text = "Cannot open the folder picker."; }
        };
        void Display()
        {
            source.IsEnabled = browse.IsEnabled = checkNow.IsEnabled = update.State != UpdateState.Checking;
            get.IsVisible = update.State == UpdateState.Available && source.Text == updateSource;
            status.Text = source.Text != updateSource ? "Save to apply this source." :
                update.State == UpdateState.Unconfigured && updateSource.Length > 0 ? "Ready to check for updates." : update.Message;
        }
        displayUpdate = Display;
        source.TextChanged += (_, _) => Display();
        checkNow.Click += async (_, _) =>
        {
            var next = source.Text?.Trim() ?? "";
            if (next.Length > 0 && !UpdateClient.Valid(next))
            {
                status.Text = "Enter an absolute folder path or an HTTPS directory without credentials, query or fragment.";
                return;
            }
            if (!sourceFile.Save(next)) { status.Text = sourceFile.Warning; return; }
            updateSource = next;
            source.Text = next;
            ScheduleUpdates(false);
            if (next.Length > 0) await CheckUpdates();
            else
            {
                update = new(UpdateState.Unconfigured);
                UpdateNavigation();
                displayUpdate();
            }
        };
        get.Click += async (_, _) =>
        {
            try
            {
                if (update.Package != null && await openUri(update.Package)) return;
                if (update.Folder != null && await Launcher.LaunchDirectoryInfoAsync(new(update.Folder))) return;
            }
            catch { }
            status.Text = "Could not open the release. Check your browser or folder access.";
        };
        displayUpdate();
        return Stack(false, 10, Label("Software updates", 19, Ink, true), status,
            LineUp("*,Auto", source, browse), Description("Use a trusted directory containing updates.json. Installation is always manual."),
            auto, Stack(true, 8, checkNow, get));
    }

    async Task<string?> SelectBackup()
    {
        using var file = (await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Restore QuantumOps settings",
            FileTypeFilter = [new("Settings backup") { Patterns = ["*.json"] }]
        })).FirstOrDefault();
        return file?.TryGetLocalPath();
    }

    Control BackupPanel(Action refresh)
    {
        var export = ActionButton("Export settings");
        var import = ActionButton("Restore settings");
        var status = Description("");
        status.IsVisible = false;
        void ShowStatus(string text) { status.Text = text; status.IsVisible = true; }
        export.Click += async (_, _) =>
        {
            try
            {
                var path = await pickFile(new() { Title = "Export QuantumOps settings",
                    SuggestedFileName = "QuantumOps-settings.json", DefaultExtension = "json", ShowOverwritePrompt = true });
                if (path == null) return;
                SettingsBackup.Capture(configuration.Value, preferences.Value, downloads.Limit).Export(path);
                ShowStatus("Settings exported.");
            }
            catch { ShowStatus("Could not export settings. Check the destination and permissions."); }
        };
        import.Click += async (_, _) =>
        {
            try
            {
                var path = await openBackup();
                if (path == null) return;
                var backup = SettingsBackup.Read(path);
                var cancel = ActionButton("Cancel");
                cancel.Click += (_, _) => HideDetails();
                var apply = ActionButton("Apply settings", primary: true);
                apply.Click += (_, _) =>
                {
                    HideDetails();
                    if (!backup.Restore(configuration, preferences, downloads))
                    {
                        ShowStatus("Restore failed. Check local storage permissions and retry.");
                        return;
                    }
                    restoring = true;
                    try { refresh(); refreshAlerts(); refreshLimit(); }
                    finally { restoring = false; }
                    ApplyAppearance();
                    LayoutSidebar();
                    if (!preferences.Value.Desktop) popupWindow?.Close();
                    ConfigureTimer();
                    ScheduleUpdates(true);
                    UpdateDiagnostics();
                    ShowStatus("Settings restored.");
                };
                var interval = backup.Alerts.Seconds == 0 ? "off" : $"{backup.Alerts.Seconds} seconds";
                ShowOverlay(Stack(false, 14, Label("Restore settings?", 22, Ink, true),
                    Description($"{backup.Theme} theme   ·   Open {backup.StartPage}   ·   Refresh {interval}"),
                    Description($"Replace appearance, startup page, tray, sidebar, update checks, alerts and parallel download limit ({backup.ParallelDownloads}). Expo credentials and local data stay on this device."),
                    Stack(true, 10, apply, cancel)), cancel, import, 485);
            }
            catch { ShowStatus("Cannot read this backup. Choose a valid QuantumOps settings file."); }
        };
        return Stack(false, 12, Label("Settings backup", 18, Ink, true),
            Description("Move preferences and notification rules between devices. Credentials, paths and project data are excluded."),
            Stack(true, 10, export, import), status);
    }
}
