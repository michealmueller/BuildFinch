using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace QuantumOps;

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
    }

    string Report(bool includePermissions = false)
    {
        // Only include explicitly safe fields. Never copy server payloads, URLs,
        // exceptions, usernames, local paths, project names or credentials.
        return string.Join(Environment.NewLine,
            $"QuantumOps {AppPreferences.Version}",
            $"{RuntimeInformation.OSDescription}  ·  {RuntimeInformation.ProcessArchitecture}",
            RuntimeInformation.FrameworkDescription,
            $"Theme   {configuration.Value.Theme} ({ActualThemeVariant})",
            workspaceReady ? $"Build source   {dataSource}" : "Expo   Not connected",
            (includePermissions && workspaceReady && api is ExpoClient ? access.Overview + Environment.NewLine : "") +
            $"Last refresh   {(!workspaceReady ? "Inactive" : ProjectDenied ? "Access denied" : offline ? "Failed" : lastRefresh == null ? "Pending" : "Successful")}",
            $"Last success   {lastRefresh?.ToString("u") ?? "None"}",
            $"Builds loaded   {builds.Count}",
            $"Downloads in queue   {downloads.Jobs.Count}",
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
        var about = ActionButton("About QuantumOps");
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
        var start = Filter(164, AppPreferences.Pages.Where(page => page != "Home").ToArray());
        start.SelectedItem = ExpoStartPage;
        var appSettings = Stack(false, 14, Label("Preferences", 19, Ink, true),
            LineUp("*,Auto", Label("Appearance"), theme), LineUp("*,Auto", Label("Open with Expo"), start));
        void Store(AppOptions next, string message)
        {
            if (restoring) return;
            configuration.Save(next);
            ApplyAppearance();
            preferencesStatus.Text = configuration.Warning ?? message;
            UpdateDiagnostics();
        }
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedItem is string value) Store(configuration.Value with { Theme = value }, "Appearance updated.");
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
            theme.SelectedItem = configuration.Value.Theme;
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
                "Forget token removes the credential, recent and default projects and offline catalogs, then closes QuantumOps. Local history and favorites stay on this device."),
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
            Stack(true, 10, run, copy), diagnosticsStatus, diagnostics), "White", new(20), 12);
        right.VerticalAlignment = VerticalAlignment.Top;
        var shortcuts = Box(Stack(false, 10, Label("Keyboard shortcuts", 17, Ink, true),
            Tip($"{ModKey}+U   Updates"),
            Tip($"{ModKey}+0   Home     ·     {ModKey}+K   Quick search     ·     {ModKey}+B   Toggle sidebar"),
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
            Description($"QuantumOps   ·   Version {AppPreferences.Version}   ·   Developer toolbox")), settings);
        Control Note(string title, string text) => Stack(false, 6, Label(title, 16, Ink, true),
            new TextBlock { Text = text, FontSize = 14, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
        var history = Stack(false, 16, Label("What’s new in 3.6", 19, Ink, true),
            Note("3.9.4  ·  Multi-project dashboard", ReleaseHighlights),
            Note("3.9.3  ·  Build controls", "Cancel active builds, retry failed Android or iOS builds and start builds from a trusted local project using EAS CLI."),
            Note("3.9.2  ·  Failure diagnostics", "Find likely causes of failed builds, review suggested fixes and see recurring failures across loaded builds."),
            Note("3.9.1  ·  Build logs", "Search Expo build logs, highlight errors and export filtered text from the build details window."),
            Note("3.9.0  ·  Build Command Center", "Follow queued and running Expo builds on Dashboard with live elapsed time, build stages and available wait estimates."),
            Note("3.8.5  ·  Release Center refinements", "Choose target platforms, pin releases, search custom tags and see when automatic downloads are paused. QA checks now account for failed builds."),
            Note("3.8.4  ·  Build automation", "Opt into automatic downloads by platform and environment, configure completion alerts and review older downloads before removal."),
            Note("3.8.3  ·  Release assistant", "Prepare store notes and copy or export a release report with platform details, readiness and QA progress."),
            Note("3.8.2  ·  Build intelligence", "See reliability, recurring Expo errors and changes in failure rate and build time for each platform and profile."),
            Note("3.8.1  ·  Release checklists", "Customize QA checks, track testing status and keep release notes and private annotations for each version."),
            Note("3.8.0  ·  Release Center", "Review Android and iOS builds by version and environment, spot missing or expiring packages and compare earlier releases."),
            Note("3.7.4  ·  Session privacy and retention", "Use a separate in-memory profile, choose service history limits and inspect local storage in Privacy Center."),
            Note("3.7.3  ·  Availability and printable reports", "Compare sampled uptime and response times and export reports in CSV, JSON or PDF."),
            Note("3.7.2  ·  Incident history", "Review outage timelines, recovery times, notes and maintenance changes in Service Monitor."),
            Note("3.7.1  ·  Scheduled domain monitoring", "Save a domain to check DNS, mail policy changes and expiry dates while QuantumOps runs."),
            Note("3.7.0  ·  Operations dashboard", "Expand the Home dashboard for service trends, incidents, approaching expirations and recent failures."),
            Note("3.6.12  ·  Domain Health advanced checks", "Compare DNS propagation, inspect mail delivery policies and opt in to DNSSEC and domain expiration checks."),
            Note("3.6.11  ·  Service Monitor history and alerts", "Add an HTTPS check from Domain Health, review sampled uptime and response trends, and schedule quiet hours."),
            Note("3.6.10  ·  Domain Health dashboard", "See which checks need attention, inspect HTTPS headers and certificates, and run another scan to compare results."),
            Note("3.6.9  ·  Email diagnostics", "Trace nested SPF policies, expand sender macros, find inherited DMARC policies and inspect DKIM public keys in Domain Health."),
            Note("3.6.8  ·  Domain Health and connectivity", "Check DNS, email policies and IP reputation in Domain Health. Test connections, review service incidents, retry failed downloads and manage local history in Privacy Center."),
            Note("3.6.7  ·  Everyday improvements", "Search download history, convert dates to Unix time and see service uptime at a glance. Press F1 for the current guide or find keyboard shortcuts in About."),
            Note("3.6.6  ·  Home improvements", $"Click a tool card or its Open button to launch it. Use the pushpin to keep favorites at the top. Press {ModKey}+F to search and use the clear button to show all tools again."),
            Note("3.6.5  ·  Midnight Mint", "Dark mode now pairs near-black backgrounds with mint buttons and highlights. The app and tray icons and the update banner match. Choose Dark under Settings → Appearance or keep System to follow your desktop."),
            Note("3.6.4  ·  Service Monitor", "Group services, filter by status and check one endpoint at a time. Set a slow response threshold, timeout and failure count for each service."),
            Note("3.6.3  ·  Test maintenance", "The automated tests now use xUnit v3. Desktop features and runtime dependencies are unchanged."),
            Note("3.6.2  ·  Service Monitor", "Rename a service without losing its history or interrupting checks. Pausing or removing a queued service now reliably skips its pending check."),
            Note("3.6.1  ·  System navigation", "Open Notifications, Updates, Settings and About from any tool. Check for updates and manage rollback on the Updates page."),
            Note("3.6.0  ·  Toolbox", "Search and pin tools on Home. Open Expo, monitor HTTP services and certificate expiry, or convert Unix timestamps."),
            Note("3.5.4  ·  Release verification", "GitHub Actions now verifies all eight release files, including the Microsoft Store package. Standalone installations can roll back to 3.5.3."),
            Note("3.5.3  ·  Microsoft Store packaging", "Microsoft Store installations receive updates through the Store. Standalone installations use the signed GitHub update feed."),
            Note("3.5.2  ·  Automated release signing", "GitHub Actions began signing the update manifest with this release."),
            Note("3.5.1  ·  Update signing", "This release adds the verification key for future GitHub updates and keeps the previous key for recovery."),
            Note("3.5.0  ·  Update security", "Check installer signatures, require a trusted publisher, review update history and roll back to the previous release. Desktop alerts tell you when an update is ready."),
            Label("What’s new in 3.4", 18, Ink, true),
            Note("3.4.1  ·  Automatic downloads", "Turning on automatic downloads now starts an available GitHub update immediately. Installation still waits for your approval."),
            Note("3.4.0  ·  Automatic updates", "Check GitHub for new versions, review release notes and download signed updates in the background. You choose when to install."),
            Note("3.3.2  ·  Installer launch", "QuantumOps opens automatically after an interactive install or upgrade on Windows and macOS. This release also introduces the MIT License. See QuantumOps-LICENSE.txt for the terms."),
            Note("3.3.1  ·  Download filenames", "Downloads of .tar.gz archives now keep both parts of the extension so archive tools can recognize the files."),
            Note("Your Expo projects", "Discover projects when you connect. Open Settings to choose a default project or resume the last one you used. Download names now use the project slug."),
            Label("Release history", 18, Ink, true),
            Note("3.2.0  ·  Tray and background activity", "Choose what happens on close, check the tray registration and open Windows taskbar settings. QuantumOps restores its tray icon after an Explorer restart."),
            Note("3.1.0  ·  Permission-aware navigation", "Settings shows your token’s effective Expo role and access for this project. Unavailable pages are disabled. Refresh to check again after a permission change."),
            Note("3.0.0  ·  Application management", "Check for updates here. Use Settings to back up preferences, restore them on another device or copy a diagnostic report with recent activity."),
            Note("2.11.0  ·  Navigation", $"Explore the sidebar and Favorites page. Press {ModKey}+K to search for a page or action."),
            Note("2.10.0  ·  Costs", "Track build spend, credits and monthly budgets."),
            Note("2.9.0  ·  Analytics", "Compare build outcomes, failures and duration."),
            Note("2.8.0  ·  Projects", "Switch Expo projects with separate favorites, filters and activity."),
            Note("2.7.0  ·  Productivity", "Save filters, browse offline and get expiration warnings. Launch at login and use tray shortcuts."),
            Note("2.6.0  ·  Build tools", "Compare builds, filter installable files, open Expo and customize alerts. Reopen the running app from the tray."),
            Note("2.5.0  ·  Direct connection", "Connect to Expo and remember a token in the system credential store."),
            Note("2.4.0  ·  Personalization", "Use dark mode, settings, diagnostics and desktop installers."),
            Note("2.3.0  ·  Dashboard", "See current builds, receive notifications and refresh automatically."),
            Note("2.2.0  ·  Downloads", "Manage transfers, review history and check file integrity."),
            Note("2.1.0  ·  Build details", "Scan QR codes, filter environments and mark favorites."),
            Note("2.0.0  ·  Expo builds", "Browse builds, copy links and download archives."));
        var features = Box(history, "White", new(24), 12);
        var help = ActionButton("Help and documentation");
        ToolTip.SetTip(help, "Press F1 on any page to open its guide.");
        var shortcuts = ActionButton("Keyboard shortcuts");
        shortcuts.Click += (_, _) => ShowShortcuts(shortcuts);
        var helpStatus = Description("");
        helpStatus.IsVisible = false;
        help.Click += async (_, _) => await OpenGuide(helpStatus);
        var system = Box(Stack(false, 18, Label("Application", 19, Ink, true),
            Stack(true, 8, help, shortcuts), helpStatus,
            Note("System", $"{RuntimeInformation.OSDescription}  ·  {RuntimeInformation.ProcessArchitecture}\n{RuntimeInformation.FrameworkDescription}"),
            Note("Data and privacy", $"Builds come directly from Expo. Saved tokens use {VaultName}. Favorites, download history and preferences stay on this device."),
            Note("License", "MIT License · Copyright (c) 2026 QuantumOps copyright holders. See the included license for the full terms."),
            Note("Acknowledgments", "QuantumOps uses Avalonia UI, QRCoder and .NET. These components retain their respective licenses.")), "White", new(24), 12);
        features.VerticalAlignment = system.VerticalAlignment = VerticalAlignment.Top;
        return new ScrollViewer { Content = new StackPanel { Spacing = 20, Margin = new(30, 20),
            Children = { heading, LineUp("*,*", system, features) } } };
    }

    Control SetupUpdates()
    {
        Control updates = AppPreferences.StoreBuild
            ? Box(Stack(false, 12, Label("Microsoft Store", 19, Ink, true),
                Description("Microsoft Store manages this installation. Check the Store library for updates. GitHub updates and rollback apply only to standalone installations.")),
                "White", new(24), 12)
            : UpdatePanel();
        return new ScrollViewer { Content = new StackPanel
        {
            Spacing = 16, Margin = new(30, 20), MaxWidth = 760,
            Children = { Label("Updates", 29, Ink, true), Description($"Installed version   ·   QuantumOps {AppPreferences.Version}"), updates }
        } };
    }
}
