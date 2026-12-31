using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace BuildFinch;

partial class MainWindow
{
    TrayRegistration? tray;
    NativeMenu? trayMenu;
    NativeMenuItem? trayRefresh, trayStatus, trayDashboard, trayAlerts, trayDownloads, traySettings;
    readonly Dictionary<string, NativeMenuItem> trayBuilds = [];
    Window? trayQr;
    internal NativeMenu? TrayMenu => trayMenu;
    bool workspaceReady, quitting;
    internal bool TrayAvailable => tray?.Available == true;

    void SetupTray(ITrayHost? host)
    {
        var menu = trayMenu = new NativeMenu();
        NativeMenuItem Add(string label, EventHandler click)
        {
            var entry = new NativeMenuItem(label);
            entry.Click += click;
            menu.Add(entry);
            return entry;
        }
        trayStatus = Add("BuildFinch · Connecting…", (_, _) => { });
        trayStatus.IsEnabled = false;
        Add("Show BuildFinch", (_, _) => RestoreFromTray());
        trayDashboard = Add("Dashboard", (_, _) => OpenSection(Section.Dashboard));
        trayRefresh = Add("Refresh builds", async (_, _) => await RefreshFromTray());
        trayRefresh.IsEnabled = false;
        menu.Add(new NativeMenuItemSeparator());
        foreach (var os in new[] { "Android", "iOS" })
        {
            var entry = new NativeMenuItem("Latest " + os) { IsEnabled = false };
            menu.Add(entry);
            trayBuilds.Add(os, entry);
        }
        menu.Add(new NativeMenuItemSeparator());
        trayDownloads = Add("Downloads", (_, _) => OpenSection(Section.Downloads));
        trayAlerts = Add("Notifications", (_, _) => OpenSection(Section.Notifications));
        traySettings = Add("Settings", (_, _) => OpenSection(Section.Settings));
        menu.Add(new NativeMenuItemSeparator());
        Add("Quit BuildFinch", (_, _) => Quit());
        host ??= OperatingSystem.IsWindows() && this.TryGetPlatformHandle()?.HandleDescriptor == "HWND"
            ? new WindowsTrayHost(this)
            : IsFlatpak ? new FlatpakTrayHost(Icon!) : new AvaloniaTrayHost(Icon!);
        tray = new TrayRegistration(host, menu, RestoreFromTray);
        tray.Changed += TrayChanged;
        Opened += (_, _) => tray.Start();
        UpdateTray();
        Closed += (_, _) => trayQr?.Close();
        Activated += (_, _) =>
        {
            if (current != Section.Notifications || VisibleUnread == 0) return;
            activity.MarkRead();
            DrawActivity();
            UpdateNavigation();
        };
    }

    void OpenSection(Section target)
    {
        if (quitting || !sidebar.IsEnabled || (ExpoPage(target) && !workspaceReady)) return;
        DismissClosePrompt();
        RestoreFromTray();
        if (overlay.IsVisible) HideDetails();
        navigate(target);
    }

    internal static Build? LatestForTray(IEnumerable<Build> source, string platform) =>
        source.Where(b => b.PlatformName == platform && b.Available).OrderByDescending(b => b.CreatedAt).FirstOrDefault();

    void UpdateTray()
    {
        if (tray == null) return;
        var projectKey = path;
        tray.SetTooltip(api is ExpoClient && workspaceReady ? $"BuildFinch · {selected.Label}" : "BuildFinch");
        trayStatus!.Header = !workspaceReady ? "BuildFinch · Toolbox" :
            ProjectDenied ? "Expo · Access denied" : offline ? "Offline · Saved builds" :
            lastRefresh == null ? "BuildFinch · Connecting…" : $"Updated {lastRefresh.Value.LocalDateTime:t}";
        traySettings!.IsEnabled = trayAlerts!.IsEnabled = true;
        trayDashboard!.IsEnabled = trayDownloads!.IsEnabled = workspaceReady;
        trayDownloads.Header = $"Downloads ({downloads.Jobs.Count})";
        trayAlerts.Header = $"Notifications ({VisibleUnread})";
        foreach (var (os, item) in trayBuilds)
        {
            var build = LatestForTray(builds, os);
            item.IsEnabled = build != null;
            item.Header = $"Latest {os}";
            if (build == null) { item.Menu = null; continue; }
            var menu = new NativeMenu();
            void Add(string text, bool enabled, Func<Task> action)
            {
                var command = new NativeMenuItem(text) { IsEnabled = enabled };
                command.Click += async (_, _) =>
                {
                    if (path != projectKey) return;
                    try { await action(); }
                    catch (Exception) { trayStatus!.Header = "Action failed · Try again in Builds"; }
                };
                menu.Add(command);
            }
            var url = build.ExpoPage;
            if (api is ExpoClient) Add(selected.Label, false, () => Task.CompletedTask);
            Add($"{build.EnvironmentName} · {build.AppVersion} ({build.AppBuildVersion})", false, () => Task.CompletedTask);
            Add("Copy link", url != null, async () =>
                trayStatus!.Header = await CopyText(url?.AbsoluteUri) ? $"{os} link copied" : "Clipboard unavailable");
            Add($"Download {build.FileType!.ToUpperInvariant()}", !offline && !downloads.Active(path, build.Id), () => Save(build));
            Add("Show QR code", url != null, () => { ShowTrayQr(build); return Task.CompletedTask; });
            Add("Open in Expo", url != null, async () =>
            {
                if (!await openUri(url!)) trayStatus!.Header = "Could not open browser";
            });
            item.Menu = menu;
        }
        tray.MenuChanged();
    }

    internal void ShowTrayQr(Build build)
    {
        if (QrPng(build) is not { } png) return;
        trayQr?.Close();
        using var stream = new MemoryStream(png);
        var bitmap = new Bitmap(stream);
        var image = new Image { Source = bitmap, Width = 264, Height = 264 };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        var qr = new Window
        {
            Title = "BuildFinch · Scan to open in Expo", Icon = Icon,
            SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = Box(Stack(false, 10, Label($"{build.PlatformName} · {build.AppVersion} ({build.AppBuildVersion})", 17, Ink, true),
                Label(build.EnvironmentName, 13, Muted), image), "White", new(20))
        };
        qr.Closed += (_, _) => { bitmap.Dispose(); if (trayQr == qr) trayQr = null; };
        trayQr = qr;
        qr.Show();
    }

    internal Task RefreshFromTray() => workspaceReady && !quitting ? Load(false) : Task.CompletedTask;

    bool BackgroundReady => workspaceReady || current != Section.Connect;

    internal bool CanHideOnClose(WindowCloseReason reason) => BackgroundReady &&
        configuration.Value.CloseToTray && !quitting && !closing && reason == WindowCloseReason.WindowClosing;

    internal void SendToTray()
    {
        if (!BackgroundReady || quitting || closing) return;
        tray?.Probe();
        if (UseTaskbar) WindowState = WindowState.Minimized;
        else Hide();
    }

    internal void RequestActivation() => Dispatcher.UIThread.Post(RestoreFromTray);

    internal void RestoreFromTray()
    {
        if (quitting || closing || lifetime.IsCancellationRequested) return;
        hideOnLogin = false;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void Quit()
    {
        quitting = true;
        DismissClosePrompt();
        Close();
    }
}
