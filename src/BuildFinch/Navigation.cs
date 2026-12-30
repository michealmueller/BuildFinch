using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;

namespace BuildFinch;

partial class MainWindow
{
    enum Section { Dashboard, Builds, Favorites, Downloads, Analytics, Costs, Notifications, Settings, About, Home, Updates, Connect }
    record Destination(Section Page, string Group, string Title, Key Key, string Icon)
    {
        public string Shortcut => Page == Section.Home ? $"{ModKey}+Shift+0" : $"{ModKey}+{(Key is Key.U or Key.L ? Key.ToString() : Key.ToString()[1..])}";
    }
    static readonly Destination[] Destinations =
    [
        new(Section.Home, "", "Home", Key.D0,
            "M3 10L12 3L21 10V21H15V14H9V21H3Z"),
        new(Section.Dashboard, "Expo", "Dashboard", Key.D1,
            "M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z"),
        new(Section.Builds, "Expo", "Builds", Key.D2,
            "M12 2L21 7V17L12 22L3 17V7Z M3 7L12 12L21 7 M12 12V22 M7.5 4.5L16.5 9.5"),
        new(Section.Downloads, "Expo", "Downloads", Key.D3,
            "M12 3V15 M7 10L12 15L17 10 M3 15V19Q3 21 5 21H19Q21 21 21 19V15"),
        new(Section.Favorites, "Expo", "Favorites", Key.D8,
            "M12 2L15 8.5L22 9.5L17 14.5L18.2 21.5L12 18L5.8 21.5L7 14.5L2 9.5L9 8.5Z"),
        new(Section.Analytics, "Insights", "Analytics", Key.D6,
            "M3 3V21H22 M8 16V11 M13 16V5 M18 16V8"),
        new(Section.Costs, "Insights", "Costs & budgets", Key.D7,
            "M20 8H5A2 2 0 0 1 5 4H18V8 M3 6V18Q3 20 5 20H21V8H20 M21 12H16V16H21"),
        new(Section.Notifications, "System", "Notifications", Key.D4,
            "M4 17H20L18 14V10C18 2 6 2 6 10V14Z M10 20Q12 23 14 20 M12 2V4"),
        new(Section.Updates, "System", "Updates", Key.U,
            "M20 9A8 8 0 0 0 5 7L3 10M3 4V10H9 M4 15A8 8 0 0 0 19 17L21 14M21 20V14H15"),
        new(Section.Settings, "System", "Settings", Key.D5,
            "M3 6H7 M11 6H21 M3 12H13 M17 12H21 M3 18H6 M10 18H21 M7 4H11V8H7Z M13 10H17V14H13Z M6 16H10V20H6Z"),
        new(Section.About, "System", "About", Key.D9,
            "M12 2A10 10 0 1 1 12 22A10 10 0 1 1 12 2 M12 11V17 M12 7V7.5")
    ];

    string HubName => configuration.Value.ShowHome ? "Home" : "Tools";
    string BackToHub => "Back to " + HubName;
    string DestinationTitle(Destination d) => d.Page == Section.Home ? HubName : d.Title;
    Section current;
    bool inExpo;
    static bool ExpoPage(Section page) => page is Section.Dashboard or Section.Builds or Section.Favorites
        or Section.Downloads or Section.Analytics or Section.Costs;
    Action openExpo = null!;
    Action<Func<Action, Control>> openLocalTool = null!;
    string ExpoStartPage => configuration.Value.StartPage == "Home" ? "Dashboard" : configuration.Value.StartPage;
    Action<Section> navigate = null!;

    Control SetupNavigation(Control main)
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var layout = SetupSidebar(host);
        var transfers = SetupDownloads();
        var dashboard = SetupDashboard();
        var analytics = SetupAnalytics();
        var costs = SetupCosts();
        var notifications = SetupNotifications();
        var saved = SetupFavorites();
        Control? settings = null, updatesPage = null;
        void Navigate(Section section)
        {
            CloseDrawer();
            if (!Allowed(section)) return;
            sessionLog.History.Record(section switch
            {
                Section.Home => DiagnosticCode.HomeOpened,
                Section.Dashboard => DiagnosticCode.DashboardOpened,
                Section.Builds => DiagnosticCode.BuildsOpened,
                Section.Favorites => DiagnosticCode.FavoritesOpened,
                Section.Downloads => DiagnosticCode.DownloadsOpened,
                Section.Analytics => DiagnosticCode.AnalyticsOpened,
                Section.Costs => DiagnosticCode.CostsOpened,
                Section.Notifications => DiagnosticCode.NotificationsOpened,
                Section.Settings => DiagnosticCode.SettingsOpened,
                Section.About => DiagnosticCode.AboutOpened,
                Section.Updates => DiagnosticCode.UpdatesOpened,
                _ => DiagnosticCode.ConnectionOpened
            });
            if (current == Section.Analytics && section != current) CancelAnalytics();
            if (section == Section.Home) inExpo = workspaceReady && !configuration.Value.ShowHome;
            if (ExpoPage(section)) inExpo = true;
            var wasWorkbench = UsingWorkbench;
            current = section;
            captionProject.IsVisible = UsingWorkbench;
            if (wasWorkbench && !UsingWorkbench) ClearInspector();
            if (wasWorkbench != UsingWorkbench) LayoutSidebar();
            localGuide = null;
            switch (section)
            {
                case Section.Home:
                    host.Content = Toolbox(openExpo, openLocalTool);
                    break;
                case Section.Updates:
                    host.Content = updatesPage ??= SetupUpdates();
                    displayUpdate?.Invoke();
                    break;
                case Section.About:
                    host.Content = SetupAbout(() => Navigate(Section.Settings));
                    break;
                case Section.Settings:
                    host.Content = settings ??= SetupSettings(Navigate);
                    UpdateDiagnostics();
                    break;
                case Section.Costs:
                    host.Content = costs;
                    if (!busy && path.Length > 0) RefreshCosts();
                    break;
                case Section.Analytics:
                    host.Content = analytics;
                    RefreshAnalytics();
                    break;
                case Section.Dashboard:
                    host.Content = dashboard;
                    DrawDashboard();
                    break;
                case Section.Notifications:
                    host.Content = notifications;
                    if (workspaceReady) activity.MarkRead();
                    DrawActivity();
                    break;
                case Section.Downloads:
                    host.Content = transfers;
                    DrawDownloads();
                    break;
                case Section.Favorites:
                    host.Content = saved;
                    DrawFavorites();
                    _ = FetchFavorites();
                    break;
                default:
                    host.Content = main;
                    Render(true);
                    break;
            }
            UpdateNavigation();
        }
        navigate = Navigate;
        openLocalTool = create =>
        {
            Navigate(Section.Home);
            host.Content = create(() => Navigate(Section.Home));
        };
        void OpenWorkspace()
        {
            workspaceReady = inExpo = true;
            var start = Enum.Parse<Section>(ExpoStartPage);
            Navigate(Allowed(start) ? start : Section.Dashboard);
        }
        openExpo = async () =>
        {
            if (workspaceReady) { OpenWorkspace(); return; }
            if (api is ExpoClient expo)
            {
                current = Section.Connect;
                sessionLog.History.Record(DiagnosticCode.ConnectionOpened);
                CloseDrawer();
                UpdateNavigation();
                await ConnectExpo(expo, host, OpenWorkspace);
                return;
            }
            OpenWorkspace();
            ConfigureTimer();
            await Load(false);
            FinishStartup();
        };
        return layout;
    }
}
