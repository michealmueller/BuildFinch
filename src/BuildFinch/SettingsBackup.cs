using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BuildFinch;

// A portable allowlist. Device access, paths, update hosts, caches and project data
// must never enter a backup, even as new settings are added to the application.
record SettingsBackup(int Format, string Theme, string StartPage, bool CloseToTray,
    bool SidebarCollapsed, bool AutoUpdates, AlertSettings Alerts, int ParallelDownloads, bool MinimizeToTaskbar = false,
    bool WeeklyUpdates = false, bool DownloadUpdates = true, bool Workbench = false, bool Frameless = true,
    int InterfaceScale = 90, bool CompactDensity = true, bool ShowHome = false)
{
    const int MaxBytes = 65536;
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    // Older backups omit preferences introduced after the first format.
                    foreach (var property in info.Properties)
                        property.IsRequired = info.Type != typeof(SettingsBackup) || property.Name is not
                            (nameof(MinimizeToTaskbar) or nameof(WeeklyUpdates) or nameof(DownloadUpdates)
                                or nameof(Workbench) or nameof(Frameless) or nameof(InterfaceScale) or nameof(CompactDensity) or nameof(ShowHome));
                }
            }
        }
    };

    public static SettingsBackup Capture(AppOptions app, AlertSettings alerts, int limit) =>
        new(1, app.Theme, app.StartPage, app.CloseToTray, app.SidebarCollapsed, app.AutoUpdates, alerts, limit,
            app.MinimizeToTaskbar, app.WeeklyUpdates, app.DownloadUpdates, app.Workbench, app.Frameless,
            app.InterfaceScale, app.CompactDensity, app.ShowHome);

    void Validate()
    {
        if (Format != 1 || !AppPreferences.Scales.Contains(InterfaceScale) || !AppPreferences.Themes.Contains(Theme) || !AppPreferences.Pages.Contains(StartPage) ||
            ParallelDownloads is < 1 or > 4 || Alerts == null || !AlertSettings.Intervals.Contains(Alerts.Seconds) ||
            !Alerts.ValidRules || Alerts.Muted?.Any(m => !AlertSettings.Environments.Contains(m)) == true ||
            Alerts.Muted?.Distinct().Count() != Alerts.Muted?.Length)
            throw new InvalidDataException();
    }

    public void Export(string path)
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static SettingsBackup Read(string path)
    {
        using var file = File.OpenRead(path);
        long size = file.Length;
        if (size > MaxBytes) throw new InvalidDataException();
        var bytes = new byte[size];
        file.ReadExactly(bytes);
        var backup = JsonSerializer.Deserialize<SettingsBackup>(bytes, Options) ?? throw new InvalidDataException();
        backup.Validate();
        return backup;
    }

    public bool Restore(AppPreferences app, AlertPreferences alerts, DownloadManager downloads)
    {
        Validate();
        var previous = app.Value;
        var oldAlerts = alerts.Value;
        var oldLimit = downloads.Limit;
        app.Save(previous with { Theme = Theme, StartPage = StartPage, CloseToTray = CloseToTray,
            MinimizeToTaskbar = MinimizeToTaskbar, SidebarCollapsed = SidebarCollapsed, AutoUpdates = AutoUpdates,
            WeeklyUpdates = WeeklyUpdates, DownloadUpdates = DownloadUpdates, Workbench = Workbench,
            Frameless = Frameless, InterfaceScale = InterfaceScale, CompactDensity = CompactDensity, ShowHome = ShowHome });
        if (app.Warning == null)
        {
            alerts.Save(Alerts);
            if (alerts.Warning == null)
            {
                if (oldLimit == ParallelDownloads) return true;
                downloads.Configure(ParallelDownloads, downloads.Folder);
                if (downloads.Warning == null) return true;
                downloads.Configure(oldLimit, downloads.Folder);
            }
            alerts.Save(oldAlerts);
        }
        app.Save(previous);
        return false;
    }
}
