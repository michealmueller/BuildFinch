using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    const double SidebarWidth = 230, RailWidth = 72, CompactAt = 1200;
    const string Mint = Palette.Mint, Quiet = "#A1B5CE", NavText = "#D4E1F1";
    const string SwitchIcon = "M4 8L12 3L20 8L12 13Z M4 12L12 17L20 12 M4 16L12 21L20 16";
    const string SearchIcon = "M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10 M15 15L21 21";
    const string PanelIcon = "M3 4H21V20H3Z M10 4V20";
    const string RefreshIcon = "M20 10A8 8 0 1 0 19 16 M20 4V10H14";
    readonly Border sidebar = new() { Background = Color(Palette.Header), HorizontalAlignment = HorizontalAlignment.Left,
        ClipToBounds = true };
    readonly Border shade = new() { Background = Color("#66071122"), IsVisible = false };
    readonly Button sidebarToggle = SideButton("Toggle sidebar");
    readonly Border brandSlot = IconSlot(FinchMark(33));
    readonly Button paletteButton = SideButton("Command palette");
    readonly Border sidebarSearch = new();
    Control systemToggle = null!, systemSearch = null!;
    readonly TextBlock connectionLabel = Label("Connecting…", 13, NavText, true);
    readonly Border signal = new() { Width = 9, Height = 9, CornerRadius = new(5) };
    readonly List<Control> expandedOnly = [];
    readonly List<Control> compactOnly = [];
    readonly Dictionary<Section, NavEntry> entries = [];
    bool narrow, drawer;
    readonly List<Grid> sectionHeadings = [];
    StackPanel sidebarHeader = null!;
    readonly StackPanel expoMenu = new() { Margin = new(12, 7, 12, 8) };
    readonly ScrollViewer expoScroll = new();
    Border sidebarFooter = null!;
    Control contentHost = null!;
    Button? switchProject;
    record NavEntry(Button Button, Border Tile, Avalonia.Controls.Shapes.Path Icon, TextBlock Title,
        Border Badge, TextBlock Number);

    static Avalonia.Controls.Shapes.Path StrokeIcon(string path, string color) => new()
    {
        Data = Geometry.Parse(path), Width = 24, Height = 24, Stroke = Color(color),
        StrokeThickness = 1.85, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
    };

    static Control SideIcon(string path, string color = Quiet) =>
        new Viewbox { Width = 20, Height = 20, Child = StrokeIcon(path, color) };

    static Button SideButton(string name)
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Padding = new(0), BorderThickness = new(0),
            CornerRadius = new(8), Background = Brushes.Transparent
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    Control Expanded(Control control) { expandedOnly.Add(control); return control; }
    Control Compact(Control control) { compactOnly.Add(control); return control; }

    static Border IconSlot(Control child) => new()
    {
        Child = child, Width = 46, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
    };

    // Native icons and the website mark are generated from these paths by packaging/icons.ps1.
    const string FinchBody = "M0 270 L89 111 Q117 76 165 70 C174 4 249 -27 291 29 L324 38 L291 60 C273 86 307 129 288 178 C271 242 198 260 108 217 Z";
    const string FinchWing = "M27 222 C80 120 107 69 171 70 C243 70 261 196 136 197 C97 198 66 197 27 222Z";
    const string FinchCheck = "M120 141 L145 166 L201 110";

    static Control FinchMark(double width)
    {
        var mark = new Canvas { Width = 324, Height = 270 };
        mark.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(FinchBody), Fill = Color("#60F0CB") });
        mark.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(FinchWing), Fill = Color("#00C5B2") });
        mark.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Data = new EllipseGeometry(new Rect(248, 31, 22, 22)), Fill = Color("#041213")
        });
        mark.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(FinchCheck), Stroke = Color("#041213"), StrokeThickness = 21,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
        });
        return new Viewbox { Width = width, Height = width * 270 / 324, Child = mark };
    }

    Control SidebarHeader()
    {
        var name = Stack(true, 0, Label("Build", 19, "White", true), Label("Finch", 19, Mint, true));
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new(46, 0, 34, 0);
        var arrow = SideIcon(PanelIcon);
        arrow.HorizontalAlignment = HorizontalAlignment.Right;
        arrow.Margin = new(0, 0, 10, 0);
        var open = SideIcon("M9 5L16 12L9 19", Quiet);
        open.Width = open.Height = 12;
        open.HorizontalAlignment = HorizontalAlignment.Right;
        systemToggle = Box(new Grid { Children =
        {
            brandSlot, Expanded(name), Expanded(arrow), Compact(open)
        } }, Palette.Header, new(0), 8);
        sidebarToggle.Height = 44;
        sidebarToggle.Click += (_, _) => ToggleSidebar();

        var keyboard = Label(ModKey + "+K", 11, Quiet, true);
        keyboard.HorizontalAlignment = HorizontalAlignment.Right;
        keyboard.Margin = new(0, 0, 12, 0);
        var prompt = Label("Quick search", 13, NavText);
        prompt.Margin = new(46, 0, 52, 0);
        systemSearch = new Grid { Children =
        {
            IconSlot(SideIcon(SearchIcon)), Expanded(prompt), Expanded(keyboard)
        } };
        paletteButton.Height = 38;
        paletteButton.Click += (_, _) => ShowCommands();
        var top = Stack(false, 7, sidebarToggle, SidebarItem(Destinations.Single(d => d.Page == Section.Home)), sidebarSearch);
        top.Margin = new(12, 12, 12, 0);
        return sidebarHeader = top;
    }

    Control SidebarFooter()
    {
        var version = Label("BuildFinch  " + AppPreferences.Version, 11, Quiet);
        var labels = Stack(false, 4, connectionLabel, version);
        labels.Margin = new(44, 0, 0, 0);
        var footer = Box(new Grid { Children = { IconSlot(signal), Expanded(labels) } }, Palette.Header, new(12, 14));
        footer.BorderBrush = Color("#2A3D56");
        footer.BorderThickness = new(0, 1, 0, 0);
        AutomationProperties.SetName(connectionLabel, "Connection status");
        UpdateSidebarStatus();
        return sidebarFooter = footer;
    }

    Control SidebarItem(Destination item)
    {
        var button = SideButton(item.Page.ToString());
        ToolTip.SetTip(button, $"{item.Title}    {item.Shortcut}");
        var text = Label(item.Title, 14, NavText, true);
        text.Margin = new(46, 0, 8, 0);
        var icon = StrokeIcon(item.Icon, Quiet);
        var number = Label("", 11, Palette.Header, true);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        var badge = Box(number, Mint, new(5, 1), 10);
        badge.Height = badge.MinWidth = 19;
        badge.HorizontalAlignment = HorizontalAlignment.Right;
        badge.IsVisible = false;
        AutomationProperties.SetName(number, item.Page + " count");
        var tile = Box(new Grid { Children =
        {
            IconSlot(new Viewbox { Width = 21, Height = 21, Child = icon }), Expanded(text), badge
        } }, Palette.Header, new(0), 8);
        button.Height = 41;
        button.Content = tile;
        entries.Add(item.Page, new(button, tile, icon, text, badge, number));
        button.Click += (_, _) => navigate(item.Page);
        button.PointerEntered += (_, _) => { if (current != item.Page) tile.Background = Color("#253B56"); };
        button.PointerExited += (_, _) => { if (current != item.Page) tile.Background = Color(Palette.Header); };
        return button;
    }

    Control SetupSidebar(Control host)
    {
        contentHost = host;
        var system = new StackPanel { Spacing = 3, Margin = new(12, 0, 12, 8) };
        expoMenu.Children.Add(ProjectButton());
        foreach (var group in Destinations.Where(d => d.Page != Section.Home).GroupBy(d => d.Group))
        {
            var items = group.Key == "System" ? system : expoMenu;
            var caption = Label(group.Key.ToUpperInvariant(), 11, Quiet, true);
            caption.LetterSpacing = 1.1;
            caption.Margin = new(15, 0, 0, 0);
            var heading = new Grid { Children =
            {
                Expanded(caption), Compact(new Border { Height = 1, Background = Color("#354860"), Margin = new(9, 0) })
            } };
            items.Children.Add(heading);
            sectionHeadings.Add(heading);
            foreach (var item in group) items.Children.Add(SidebarItem(item));
        }
        var header = SidebarHeader();
        var footer = SidebarFooter();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(system, Dock.Bottom);
        sidebar.Child = new DockPanel { Children = { header, footer, system, expoScroll } };
        var shell = new Grid { Children = { host, shade, sidebar } };
        shade.PointerPressed += (_, e) => { e.Handled = true; CloseDrawer(); };
        narrow = Width / UiScale < CompactAt;
        FitSidebar(Height);
        LayoutSidebar();
        var duration = TimeSpan.FromMilliseconds(160);
        sidebar.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = duration, Easing = new CubicEaseOut() }];
        host.Transitions = [new ThicknessTransition { Property = MarginProperty, Duration = duration, Easing = new CubicEaseOut() }];
        return shell;
    }

    void FitSidebar(double height)
    {
        // Tools and System stay docked while the Expo menu can scroll.
        var small = height < 725 || configuration.Value.CompactDensity;
        expoMenu.Spacing = small ? 1 : 3;
        sidebarHeader.Margin = new(12, small ? 3 : 12, 12, 0);
        sidebarHeader.Spacing = small ? 2 : 7;
        sidebarToggle.Height = small ? 32 : 44;
        paletteButton.Height = configuration.Value.Frameless ? 28 : small ? 29 : 38;
        sidebarFooter.Padding = new(12, small ? 4 : 14);
        var density = Math.Clamp((height - (small ? 540 : 610)) / 275, 0, 1);
        foreach (var heading in sectionHeadings) heading.Height = 16 + 19 * density;
        foreach (var entry in entries.Values) entry.Button.Height = 24 + (configuration.Value.CompactDensity ? 10 : 17) * density;
    }

    void LayoutSidebar()
    {
        bool open = narrow || UsingWorkbench ? drawer : !configuration.Value.SidebarCollapsed;
        brandSlot.Child = UsingWorkbench && !open ? SideIcon(PanelIcon, Mint) : FinchMark(33);
        sidebar.Width = open ? SidebarWidth : RailWidth;
        contentHost.Margin = new(open && !narrow && !UsingWorkbench ? SidebarWidth : RailWidth, 0, 0, 0);
        shade.IsVisible = drawer;
        contentHost.IsEnabled = !drawer;
        foreach (var c in expandedOnly) c.IsVisible = open;
        foreach (var c in compactOnly) c.IsVisible = !open;
        foreach (var entry in entries.Values)
        {
            entry.Badge.VerticalAlignment = open ? VerticalAlignment.Center : VerticalAlignment.Top;
            entry.Badge.Margin = open ? new(0, 0, 10, 0) : new(0);
        }
        ToolTip.SetTip(sidebarToggle, $"{(open ? "Collapse" : "Expand")} sidebar    {ModKey}+B");
        AutomationProperties.SetHelpText(sidebarToggle, open ? "Expanded" : "Collapsed");
        UpdateSidebarStatus();
    }

    void ToggleSidebar()
    {
        if (narrow || UsingWorkbench) drawer = !drawer;
        else
        {
            configuration.Save(configuration.Value with { SidebarCollapsed = !configuration.Value.SidebarCollapsed });
            preferencesStatus.Text = configuration.Warning ?? "Sidebar preference saved.";
        }
        LayoutSidebar();
    }

    void CloseDrawer()
    {
        if (!drawer) return;
        drawer = false;
        LayoutSidebar();
    }

    void UpdateSidebarStatus()
    {
        var status = !inExpo ? "Toolbox" : ProjectDenied ? "Access denied" : busy && offline ? "Reconnecting…" : offline ? "Offline" : lastRefresh == null ? "Connecting…" :
            dataSource == "Sample data" ? "Sample data" : sessionOnly ? "Expo · Session only" : "Connected to Expo";
        connectionLabel.Text = status;
        signal.Background = Color(!inExpo ? Mint : offline && !busy ? "#FF9DAE" : lastRefresh == null || offline ? "#FFD180" : Mint);
        ToolTip.SetTip(signal, $"{status} · BuildFinch {AppPreferences.Version}");
        if (switchProject != null)
        {
            AutomationProperties.SetHelpText(switchProject, selected.Label);
            ToolTip.SetTip(switchProject, $"Switch project · {selected.Label}");
        }
    }

    void UpdateNavigation()
    {
        var hub = entries[Section.Home];
        hub.Title.Text = HubName;
        AutomationProperties.SetName(hub.Button, HubName);
        hub.Icon.Data = Geometry.Parse(configuration.Value.ShowHome ? Destinations[0].Icon : SwitchIcon);
        expoScroll.Content = inExpo ? expoMenu : null;
        UpdateSidebarStatus();
        foreach (var (section, item) in entries)
        {
            var active = current == section;
            var available = Allowed(section);
            item.Button.IsEnabled = available;
            item.Tile.Opacity = available ? 1 : 0.52;
            var destination = Destinations.First(d => d.Page == section);
            var reason = section == Section.Costs ? access.CostStatus : access.BuildStatus;
            ToolTip.SetTip(item.Button, available ? $"{DestinationTitle(destination)}    {destination.Shortcut}" :
                $"{destination.Title} · {reason}. See Settings for permissions.");
            item.Tile.Background = Color(active ? "#194650" : Palette.Header);
            item.Title.Foreground = Color(active ? Mint : NavText);
            item.Icon.Stroke = Color(active ? Mint : Quiet);
            var n = section switch { Section.Notifications => VisibleUnread, Section.Downloads => downloads.Jobs.Count,
                Section.Updates when update.State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready or UpdateState.InstallFailed or UpdateState.PublisherBlocked => 1, _ => 0 };
            item.Number.Text = n > 0 ? n.ToString() : "";
            item.Badge.IsVisible = n > 0;
            AutomationProperties.SetHelpText(item.Button, (!available ? reason : active ? "Current page" : "Open page") +
                (section == Section.Updates && n > 0 ? " · Update available" : n > 0 ? $" · {n} {(section == Section.Downloads ? "in queue" : "unread")}" : ""));
        }
        UpdateTray();
    }
}
