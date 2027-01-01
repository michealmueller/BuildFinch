using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace BuildFinch;

partial class MainWindow
{
    readonly AppPreferences configuration;
    readonly TextBlock preferencesStatus = Label("", 13, Muted);
    readonly TextBlock diagnosticsStatus = Label("", 13, Muted);
    readonly SelectableTextBlock diagnostics = new() { TextWrapping = TextWrapping.Wrap,
        FontSize = 14, Foreground = Color(Ink), LineHeight = 25 };
    ConnectionCheck? check;

    void ApplyAppearance()
    {
        RequestedThemeVariant = configuration.Value.Theme switch
        {
            "Dark" => ThemeVariant.Dark, "Light" => ThemeVariant.Light, _ => ThemeVariant.Default
        };
        Palette.Apply(ActualThemeVariant);
        ApplyWindowStyle();
        ApplyWorkspacePreferences();
    }

    string Report(bool includePermissions = false)
    {
        // Only include explicitly safe fields. Never copy server payloads, URLs,
        // exceptions, usernames, local paths, project names or credentials.
        return string.Join(Environment.NewLine,
            $"BuildFinch {AppPreferences.Version}",
            $"{RuntimeInformation.OSDescription}  ·  {RuntimeInformation.ProcessArchitecture}",
            RuntimeInformation.FrameworkDescription,
            $"Theme   {configuration.Value.Theme} ({ActualThemeVariant})",
            workspaceReady ? $"Build source   {dataSource}" : "Expo   Not connected",
            (includePermissions && workspaceReady && api is ExpoClient ? access.Overview + Environment.NewLine : "") +
            $"Last refresh   {(!workspaceReady ? "Inactive" : ProjectDenied ? "Access denied" : offline ? "Failed" : lastRefresh == null ? "Pending" : "Successful")}",
            $"Last success   {lastRefresh?.ToString("u") ?? "None"}",
            $"Builds loaded   {builds.Count}",
            $"Downloads in queue   {downloads.Jobs.Count}",
            AppPreferences.PortableLinux ? "Software updates   Replace AppImage or Flatpak" :
            AppPreferences.StoreBuild ? "Software updates   Microsoft Store" :
                $"Software updates   {update.State}   ·   {(!configuration.Value.AutoUpdates ? "Manual" : configuration.Value.WeeklyUpdates ? "Weekly" : "Daily")}" +
                Environment.NewLine + SecurityReport(),
            TrayReport,
            $"Automatic refresh   {(preferences.Value.Seconds == 0 ? "Off" : preferences.Value.Seconds + " seconds")}",
            check == null ? "Connection check   Not run" :
                $"{check.Result}   ·   {check.Milliseconds} ms{Environment.NewLine}Checked   {check.Time:u}",
            "Recent activity  ·  UTC", sessionLog.Report());
    }

    void UpdateDiagnostics()
    {
        diagnostics.Text = Report();
    }

    Control SetupSettings(Action<Section> navigate)
    {
        var panel = new DockPanel { Margin = new(30, 20, 30, 20) };
        var about = ActionButton("About BuildFinch");
        about.Click += (_, _) => navigate(Section.About);
        var privacy = ActionButton("Privacy Center");
        privacy.Click += (_, _) => ShowPrivacy(privacy);
        var heading = LineUp("*,Auto,Auto", Label("Settings", 29, Ink, true), privacy, about);
        heading.Margin = new(0, 0, 0, 18);
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        TextBlock Tip(string text) => new() { Text = text, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19 };
        var theme = Filter(164, AppPreferences.Themes);
        theme.SelectedItem = configuration.Value.Theme;
        var frame = Filter(164, "Frameless", "System");
        frame.SelectedIndex = configuration.Value.Frameless ? 0 : 1;
        Avalonia.Automation.AutomationProperties.SetName(frame, "Window style");
        var layout = Filter(164, "Classic", "Workbench");
        layout.SelectedIndex = configuration.Value.Workbench ? 1 : 0;
        Avalonia.Automation.AutomationProperties.SetName(layout, "Builds layout");
        var start = Filter(164, AppPreferences.Pages.Where(page => page != "Home").ToArray());
        start.SelectedItem = ExpoStartPage;
        var scale = Filter(164, AppPreferences.Scales.Select(n => $"{n}%").ToArray());
        var density = Filter(164, "Compact", "Comfortable");
        Avalonia.Automation.AutomationProperties.SetName(scale, "Interface scale");
        Avalonia.Automation.AutomationProperties.SetName(density, "Interface density");
        var home = new CheckBox { Content = "Show Home page" };
        var reset = ActionButton("Reset appearance");
        var syncing = false;
        syncAppearance = () =>
        {
            syncing = true;
            try
            {
                var options = configuration.Value;
                theme.SelectedItem = options.Theme;
                frame.SelectedIndex = options.Frameless ? 0 : 1;
                layout.SelectedIndex = options.Workbench ? 1 : 0;
                scale.SelectedIndex = Array.IndexOf(AppPreferences.Scales, options.InterfaceScale);
                density.SelectedIndex = options.CompactDensity ? 0 : 1;
                home.IsChecked = options.ShowHome;
            }
            finally { syncing = false; }
        };
        syncAppearance();
        var appSettings = Stack(false, 14, Label("Preferences", 19, Ink, true),
            LineUp("*,Auto", Label("Appearance"), theme),
            LineUp("*,Auto", Label("Window style"), frame),
            LineUp("*,Auto", Label("Builds layout"), layout),
            LineUp("*,Auto", Label("Interface scale"), scale),
            LineUp("*,Auto", Label("Interface density"), density),
            reset, LineUp("*,Auto", Label("Open with Expo"), start), home,
            Tip("Show Home at startup instead of opening Expo. When hidden, use Tools for standalone utilities."));
        void Store(AppOptions next, string message)
        {
            if (restoring || syncing) return;
            configuration.Save(next);
            ApplyAppearance();
            preferencesStatus.Text = configuration.Warning ?? message;
            UpdateDiagnostics();
        }
        scale.SelectionChanged += (_, _) =>
        {
            if (scale.SelectedIndex >= 0)
                Store(configuration.Value with { InterfaceScale = AppPreferences.Scales[scale.SelectedIndex] }, "Interface scale updated.");
        };
        density.SelectionChanged += (_, _) =>
        {
            if (density.SelectedIndex >= 0)
                Store(configuration.Value with { CompactDensity = density.SelectedIndex == 0 }, "Interface density updated.");
        };
        home.IsCheckedChanged += (_, _) =>
            Store(configuration.Value with { ShowHome = home.IsChecked == true }, "Startup preference updated.");
        reset.Click += (_, _) =>
        {
            Store(configuration.Value with
            {
                Theme = "System", Frameless = true, Workbench = false, InterfaceScale = 90,
                CompactDensity = true, SidebarCollapsed = false
            }, "Appearance reset to defaults.");
            LayoutSidebar();
        };
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedItem is string value) Store(configuration.Value with { Theme = value }, "Appearance updated.");
        };
        frame.SelectionChanged += (_, _) =>
        {
            if (frame.SelectedIndex >= 0)
                Store(configuration.Value with { Frameless = frame.SelectedIndex == 0 }, "Window style updated.");
        };
        layout.SelectionChanged += (_, _) =>
        {
            if (layout.SelectedIndex >= 0)
                Store(configuration.Value with { Workbench = layout.SelectedIndex == 1 }, "Layout updated. Open Builds to view it.");
        };
        start.SelectionChanged += (_, _) =>
        {
            if (start.SelectedItem is string value) Store(configuration.Value with { StartPage = value }, "Expo opening page updated.");
        };
        var background = new CheckBox { Content = "Keep running when I close the window",
            IsChecked = configuration.Value.CloseToTray };
        background.AttachedToVisualTree += (_, _) => background.IsChecked = configuration.Value.CloseToTray;
        var destination = Filter(145, TrayLocation, MinimizedLocation);
        void SyncBackground()
        {
            destination.SelectedIndex = configuration.Value.MinimizeToTaskbar ? 1 : 0;
            destination.IsEnabled = configuration.Value.CloseToTray;
            UpdateBackgroundInfo();
        }
        SyncBackground();
        background.IsCheckedChanged += (_, _) =>
        {
            Store(configuration.Value with { CloseToTray = background.IsChecked == true }, "Background preference updated.");
            SyncBackground();
        };
        destination.SelectionChanged += (_, _) =>
        {
            Store(configuration.Value with { MinimizeToTaskbar = destination.SelectedIndex == 1 }, "Background preference updated.");
            UpdateBackgroundInfo();
        };
        var backup = BackupPanel(() =>
        {
            syncAppearance();
            start.SelectedItem = ExpoStartPage;
            background.IsChecked = configuration.Value.CloseToTray;
            SyncBackground();
            preferencesStatus.Text = "";
        });
        var startup = ActionButton("Startup & offline");
        startup.Click += (_, _) => ShowStartupOptions(startup);
        appSettings.Children.Add(startup);
        var notificationOptions = ActionButton("Notifications & refresh");
        notificationOptions.Click += (_, _) => navigate(Section.Notifications);
        var transferOptions = ActionButton("Download settings");
        transferOptions.Click += (_, _) => navigate(Section.Downloads);
        preferencesStatus.Text = configuration.Warning ?? "";
        preferencesStatus.TextWrapping = TextWrapping.Wrap;
        var forget = ActionButton("Forget token");
        forget.Click += async (_, _) =>
        {
            if (downloads.Jobs.Count > 0)
            {
                preferencesStatus.Text = "Finish or cancel downloads before disconnecting.";
                return;
            }
            IsEnabled = false;
            if (await ForgetToken())
            {
                if (!lifetime.IsCancellationRequested) Quit();
            }
            else
            {
                preferencesStatus.Text = "Could not remove the token. Unlock your credential store and try again.";
                IsEnabled = true;
            }
        };
        var projectPanel = DefaultProjectPanel();
        DrawPermissions();
        var connection = Stack(false, 12, Label("Expo connection", 18, Ink, true),
            credentialInfo, Tip(PrivateSession.Enabled ? "Forget token closes this session and leaves your saved profile intact." :
                "Forget token removes the credential, recent and default projects and offline catalogs, then closes BuildFinch. Local history and favorites stay on this device."),
            forget);
        var connectionPanel = Box(connection, "White", new(20), 12);
        appSettings.Children.Add(preferencesStatus);
        var left = new StackPanel { Spacing = 14, Children =
            { Box(appSettings, "White", new(20), 12), projectPanel, BackgroundPanel(background, destination),
                Box(backup, "White", new(20), 12),
                connectionPanel,
                Box(Stack(false, 12, Label("More settings", 16, Ink, true),
                    Stack(true, 10, notificationOptions, transferOptions)), "White", new(20), 12) } };
        var run = ActionButton("Run diagnostics", primary: true);
        var copy = ActionButton("Copy report");
        var logs = ActionButton("Logs & Diagnostics");
        logs.Click += (_, _) => ShowDiagnosticLog(logs);
        panel.AttachedToVisualTree += (_, _) =>
        {
            permissionsCard.IsVisible = projectPanel.IsVisible = connectionPanel.IsVisible = workspaceReady && api is ExpoClient;
            transferOptions.IsVisible = workspaceReady;
            run.IsVisible = workspaceReady;
        };
        run.Click += async (_, _) =>
        {
            if (!workspaceReady) return;
            run.IsEnabled = false;
            diagnosticsStatus.Text = "Checking Expo access and build list…";
            try
            {
                var scope = path;
                var before = access;
                installedSignature = await PublisherCheck.RunningApplication(lifetime.Token);
                var result = await api.Check(lifetime.Token);
                if (scope != path || lifetime.IsCancellationRequested) return;
                if (!busy && before == access && result.Access is { } verified && api is ExpoClient)
                {
                    if (verified.Blocked)
                    {
                        offline = true;
                        ApplyAccess(verified);
                        UpdateConnection();
                        UpdateSidebarStatus();
                        Render(true);
                        if (current == Section.Dashboard) DrawDashboard();
                    }
                    else if (offline)
                    {
                        await Load(false);
                        if (scope != path) return;
                    }
                    else if (access.Account != verified.Account)
                        ApplyAccess(verified);
                }
                check = result;
                sessionLog.History.Record(DiagnosticCode.DiagnosticCheck);
                UpdateDiagnostics();
                diagnosticsStatus.Text = check.Result;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally { run.IsEnabled = true; }
        };
        copy.Click += async (_, _) =>
        {
            try
            {
                UpdateDiagnostics();
                if (Clipboard == null) throw new InvalidOperationException();
                await Clipboard.SetTextAsync(Report(includePermissions: true));
                diagnosticsStatus.Text = "Report copied.";
            }
            catch { diagnosticsStatus.Text = "Cannot access clipboard."; }
        };
        var right = Box(Stack(false, 14, Label("Diagnostics", 19, Ink, true),
            Tip("Copy a support report or check a connected Expo project. Addresses, paths and project data are excluded."),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { run, copy, logs } },
            diagnosticsStatus, sharingPanel, diagnostics), "White", new(20), 12);
        right.VerticalAlignment = VerticalAlignment.Top;
        var shortcuts = Box(Stack(false, 10, Label("Keyboard shortcuts", 17, Ink, true),
            Tip($"{ModKey}+U   Updates"),
            Tip($"{ModKey}+Shift+0   Tools or Home     ·     {ModKey}+K   Quick search     ·     {ModKey}+B   Toggle sidebar"),
            Tip($"{ModKey} + plus, minus or wheel   Zoom     ·     {ModKey}+0   Reset to 90%"),
            Tip($"{ModKey}+F   Find builds     ·     {ModKey}+R or F5   Refresh"),
            Tip($"{ModKey}+D   Downloads     ·     {ModKey}+,   Settings"),
            Tip($"{ModKey}+1–5   Dashboard, Builds, Downloads, Notifications, Settings"),
            Tip($"{ModKey}+6   Analytics     ·     {ModKey}+7   Costs"),
            Tip($"{ModKey}+8   Favorites     ·     {ModKey}+9   About     ·     Esc   Close")), "White", new(20), 12);
        panel.Children.Add(new ScrollViewer { Content = LineUp("1.1*,*", left,
            new StackPanel { Spacing = 14, Children = { permissionsCard, right, shortcuts } }) });
        return panel;
    }

    Control SetupAbout(Action back)
    {
        var settings = ActionButton("Back to settings");
        settings.Click += (_, _) => back();
        var heading = LineUp("*,Auto", Stack(false, 3, Label("About", 29, Ink, true),
            Description($"BuildFinch   ·   Version {AppPreferences.Version}")), settings);
        Control Note(string title, string text) => Stack(false, 6, Label(title, 16, Ink, true),
            new TextBlock { Text = text, FontSize = 14, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
        var history = Stack(false, 16, Label("What’s new in 3.10", 19, Ink, true),
            Note("3.10.14  ·  Service alerts and download history", ReleaseHighlights),
            Note("3.10.13  ·  Flatpak desktop integration", FlatpakHighlights),
            Note("3.10.12  ·  Linux AppImage updates", AppImageHighlights),
            Note("3.10.11  ·  Package inspection and signed checksums", PackageInspectionHighlights),
            Note("3.10.10  ·  Build details and QR zoom", "Details + QR now shows build settings beside the QR code. Select the code to enlarge it, then press Escape to return. Expand Timing or Source & build ID for more information."),
            Note("3.10.9  ·  Faster release builds", "BuildFinch now builds all four desktop packages in parallel. Each release still checks every package before signing the update manifest. You can install updates as usual."),
            Note("3.10.8  ·  Quieter refresh logs", "Routine automatic refreshes no longer fill your logs. Failures and recoveries stay visible. When diagnostic sharing is on, BuildFinch sends a refresh count with the next batch of events."),
            Note("3.10.7  ·  Windows installer dialogs", "Windows Setup now includes error and files-in-use dialogs. Search and export recent events under Logs & Diagnostics. Configured builds share activity and errors with Better Stack by default. Turn sharing off in Settings."),
            Note("3.10.6  ·  About BuildFinch", "Open About to see what BuildFinch does and find the source code on GitHub. The buttons now wrap to fit narrower windows."),
            Note("3.10.5  ·  Expo-first workspace", "Expo opens at startup. Find standalone utilities in Tools or enable Show Home page in Settings. Classic and Workbench now default to 90% scale and Compact density. Adjust both in Settings."),
            Note("3.10.4  ·  Frameless window", "Classic and Workbench now use a frameless window with Quick search in the title bar. Choose System under Settings > Window style to restore the desktop frame."),
            Note("3.10.3  ·  Workbench", "Choose Workbench in Settings under Builds layout to inspect logs, errors and artifacts beside your build list. Classic remains the default."),
            Note("3.10.2  ·  Fresh installation", "BuildFinch now uses its own installation folder and profile. Earlier settings and credentials stay separate."));
        var features = Box(history, "White", new(24), 12);
        var help = ActionButton("Help and documentation");
        ToolTip.SetTip(help, "Press F1 on any page to open its guide.");
        var shortcuts = ActionButton("Keyboard shortcuts");
        shortcuts.Click += (_, _) => ShowShortcuts(shortcuts);
        var helpStatus = Description("");
        helpStatus.IsVisible = false;
        help.Click += async (_, _) => await OpenGuide(helpStatus);
        var source = ActionButton("Source on GitHub");
        source.Click += async (_, _) => await OpenProjectPage(ProjectUrl, helpStatus);
        var system = Box(Stack(false, 18,
            Note("Application", "BuildFinch is a free, open-source desktop app for managing Expo Application Services (EAS) builds. " +
                "Track Android and iOS builds, investigate failures in the logs, and download or share builds for testing."),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { help, shortcuts, source } }, helpStatus,
            Note("System", $"{RuntimeInformation.OSDescription}  ·  {RuntimeInformation.ProcessArchitecture}\n{RuntimeInformation.FrameworkDescription}"),
            Note("Data and privacy", $"Builds come directly from Expo. Saved tokens use {VaultName}. Favorites, download history and preferences stay on this device."),
            Note("License", "BuildFinch is distributed under the MIT License. See the included license for the copyright notice and full terms."),
            Note("Acknowledgments", "BuildFinch uses Avalonia UI, QRCoder and .NET. These components retain their respective licenses.")), "White", new(24), 12);
        features.VerticalAlignment = system.VerticalAlignment = VerticalAlignment.Top;
        return new ScrollViewer { Content = new StackPanel { Spacing = 20, Margin = new(30, 20),
            Children = { heading, LineUp("*,*", system, features) } } };
    }

    Control SetupUpdates()
    {
        Control updates = AppPreferences.PortableLinux
            ? Box(Description("Update this installation by replacing the AppImage or installing the newer Flatpak bundle. The standalone archive updater cannot replace these packages."), "White", new(24), 12)
            : AppPreferences.StoreBuild
            ? Box(Stack(false, 12, Label("Microsoft Store", 19, Ink, true),
                Description("Microsoft Store manages this installation. Check the Store library for updates. GitHub updates and rollback apply only to standalone installations.")),
                "White", new(24), 12)
            : UpdatePanel();
        return new ScrollViewer { Content = new StackPanel
        {
            Spacing = 16, Margin = new(30, 20), MaxWidth = 760,
            Children = { Label("Updates", 29, Ink, true), Description($"Installed version   ·   BuildFinch {AppPreferences.Version}"), updates }
        } };
    }
}
