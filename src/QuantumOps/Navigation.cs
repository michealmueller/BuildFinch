using Avalonia.Controls;
using Avalonia.Layout;

namespace QuantumOps;

partial class MainWindow
{
    enum Section { Dashboard, Builds, Favorites, Downloads, Analytics, Costs, Notifications, Settings, About, Home }
    record Destination(Section Page, string Group, string Title, int Key, string Icon);
    static readonly Destination[] Destinations =
    [
        new(Section.Home, "Workspace", "Home", 0,
            "M3 10L12 3L21 10V21H15V14H9V21H3Z"),
        new(Section.Dashboard, "Workspace", "Dashboard", 1,
            "M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z"),
        new(Section.Builds, "Workspace", "Builds", 2,
            "M12 2L21 7V17L12 22L3 17V7Z M3 7L12 12L21 7 M12 12V22 M7.5 4.5L16.5 9.5"),
        new(Section.Downloads, "Workspace", "Downloads", 3,
            "M12 3V15 M7 10L12 15L17 10 M3 15V19Q3 21 5 21H19Q21 21 21 19V15"),
        new(Section.Favorites, "Workspace", "Favorites", 8,
            "M12 2L15 8.5L22 9.5L17 14.5L18.2 21.5L12 18L5.8 21.5L7 14.5L2 9.5L9 8.5Z"),
        new(Section.Analytics, "Insights", "Analytics", 6,
            "M3 3V21H22 M8 16V11 M13 16V5 M18 16V8"),
        new(Section.Costs, "Insights", "Costs & budgets", 7,
            "M20 8H5A2 2 0 0 1 5 4H18V8 M3 6V18Q3 20 5 20H21V8H20 M21 12H16V16H21"),
        new(Section.Notifications, "System", "Notifications", 4,
            "M4 17H20L18 14V10C18 2 6 2 6 10V14Z M10 20Q12 23 14 20 M12 2V4"),
        new(Section.Settings, "System", "Settings", 5,
            "M3 6H7 M11 6H21 M3 12H13 M17 12H21 M3 18H6 M10 18H21 M7 4H11V8H7Z M13 10H17V14H13Z M6 16H10V20H6Z"),
        new(Section.About, "System", "About", 9,
            "M12 2A10 10 0 1 1 12 22A10 10 0 1 1 12 2 M12 11V17 M12 7V7.5")
    ];

    Section current;
    Action openExpo = null!;
    Action<Func<Action, Control>> openLocalTool = null!;
    string ExpoStartPage => configuration.Value.StartPage == "Home" ? "Dashboard" : configuration.Value.StartPage;
    Action<Section> navigate = null!;

    Control SetupNavigation(Control main)
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var layout = SetupSidebar(host);
        var root = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var transfers = SetupDownloads();
        var dashboard = SetupDashboard();
        var analytics = SetupAnalytics();
        var costs = SetupCosts();
        var notifications = SetupNotifications();
        var saved = SetupFavorites();
        Control? settings = null;
        void Navigate(Section section)
        {
            CloseDrawer();
            if (!Allowed(section)) return;
            if (current == Section.Analytics && section != current) CancelAnalytics();
            current = section;
            if (section != Section.Home) root.Content = layout;
            switch (section)
            {
                case Section.Home:
                    root.Content = Toolbox(openExpo, openLocalTool);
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
                    activity.MarkRead();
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
            root.Content = create(() => Navigate(Section.Home));
        };
        return root;
    }
}
