using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace BuildFinch;

partial class MainWindow
{
    readonly Diagnostics sessionLog = new();
    readonly Func<Task<string?>> openBackup;
    Action refreshAlerts = null!;
    Action refreshLimit = null!;
    bool restoring;

    static TextBlock Description(string text) => new()
    {
        Text = text, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21
    };

    async Task<string?> SelectBackup()
    {
        using var file = (await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Restore BuildFinch settings",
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
                var path = await pickFile(new() { Title = "Export BuildFinch settings",
                    SuggestedFileName = "BuildFinch-settings.json", DefaultExtension = "json", ShowOverwritePrompt = true });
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
                    refreshUpdateControls?.Invoke();
                    ScheduleUpdates(true);
                    UpdateDiagnostics();
                    ShowStatus("Settings restored.");
                };
                var interval = backup.Alerts.Seconds == 0 ? "off" : $"{backup.Alerts.Seconds} seconds";
                ShowOverlay(Stack(false, 14, Label("Restore settings?", 22, Ink, true),
                    Description($"{backup.Theme} theme   Ã‚Â·   Open {backup.StartPage}   Ã‚Â·   Refresh {interval}"),
                    Description($"Replace appearance, startup page, tray, sidebar, update checks, alerts and parallel download limit ({backup.ParallelDownloads}). Expo credentials and local data stay on this device."),
                    Stack(true, 10, apply, cancel)), cancel, import, 485);
            }
            catch { ShowStatus("Cannot read this backup. Choose a valid BuildFinch settings file."); }
        };
        return Stack(false, 12, Label("Settings backup", 18, Ink, true),
            Description("Move preferences and notification rules between devices. Credentials, paths and project data are excluded."),
            Stack(true, 10, export, import), status);
    }
}
