using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Hit = Avalonia.Controls.Win32Properties.Win32HitTestValue;

namespace BuildFinch;

partial class MainWindow
{
    const int CaptionHeight = 40;
    readonly TextBlock captionProject = Label("", 13, NavText);
    readonly Border captionSearch = new() { Width = 300, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid resizeEdges = new();
    Grid? titleBar;
    Control frameToggle = null!, frameSearch = null!;
    bool? appliedFrame;

    void ToggleMaximize()
    {
        if (CanResize && WindowState != WindowState.FullScreen)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    static Button CaptionButton(string name, string icon, Action click, Hit hit)
    {
        var button = SideButton(name);
        button.Width = 46;
        button.Height = CaptionHeight;
        button.CornerRadius = new(0);
        var tile = Box(SideIcon(icon, "White"), "Transparent", new(0));
        button.Content = tile;
        Win32Properties.SetNonClientHitTestResult(button, hit);
        button.PointerEntered += (_, _) => tile.Background = Color(hit == Hit.Close ? "#C42B1C" : "#354860");
        button.PointerExited += (_, _) => tile.Background = Brushes.Transparent;
        button.Click += (_, _) => click();
        return button;
    }

    Control SetupWindowFrame(Control workspace)
    {
        var collapse = Label("Collapse sidebar", 13, NavText);
        collapse.Margin = new(46, 0, 0, 0);
        frameToggle = new Grid { Children = { IconSlot(SideIcon(PanelIcon, Mint)), Expanded(collapse) } };
        frameSearch = Box(LineUp("Auto,*,Auto", SideIcon(SearchIcon), Label("Quick search", 13, NavText),
            Label(ModKey + "+K", 12, Quiet, true)), "#253B56", new(10, 3), 6);
        Win32Properties.SetNonClientHitTestResult(paletteButton, Hit.Client);
        var brand = Stack(true, 0, FinchMark(26), Label("  Build", 17, "White", true), Label("Finch", 17, Mint, true));
        var identity = LineUp("Auto,*", brand, captionProject);
        identity.Margin = new(16, 0, 10, 0);
        identity.IsHitTestVisible = false;
        var drag = new Border { Background = Color(Palette.Header) };
        Win32Properties.SetNonClientHitTestResult(drag, Hit.Caption);
        drag.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximize();
            else BeginMoveDrag(e);
            e.Handled = true;
        };

        const string square = "M6 6H18V18H6Z", restore = "M6 9H15V18H6Z M9 9V6H18V15H15";
        var minimize = CaptionButton("Minimize window", "M5 13H19", () => WindowState = WindowState.Minimized, Hit.MinButton);
        var maximize = CaptionButton("Maximize window", square, ToggleMaximize, Hit.MaxButton);
        var close = CaptionButton("Close window", "M6 6L18 18 M18 6L6 18", Close, Hit.Close);
        var buttons = Stack(true, 0, minimize, maximize, close);
        buttons.VerticalAlignment = VerticalAlignment.Stretch;
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        titleBar = new Grid
        {
            Name = "BuildFinchTitleBar", Height = CaptionHeight, ColumnDefinitions = new("*,Auto,*"),
            Children = { drag, identity, captionSearch, buttons }
        };
        Grid.SetColumnSpan(drag, 3);
        Grid.SetColumn(captionSearch, 1);
        Grid.SetColumn(buttons, 2);
        DockPanel.SetDock(titleBar, Dock.Top);
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            bool maximized = WindowState == WindowState.Maximized;
            var name = maximized ? "Restore window" : "Maximize window";
            AutomationProperties.SetName(maximize, name);
            ToolTip.SetTip(maximize, name);
            ((Border)maximize.Content!).Child = SideIcon(maximized ? restore : square, "White");
            UpdateFrameVisibility();
        };
        void EnableSearch() => captionSearch.IsEnabled = !overlay.IsVisible && !closePrompt.IsVisible && sidebar.IsEnabled;
        overlay.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) EnableSearch(); };
        closePrompt.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) EnableSearch(); };
        sidebar.PropertyChanged += (_, e) => { if (e.Property == IsEnabledProperty) EnableSearch(); };
        if (OperatingSystem.IsLinux()) AddResizeEdges();
        ApplyWindowStyle();
        return new Grid { Children = { new DockPanel { Children = { titleBar, workspace } }, resizeEdges } };
    }

    void ApplyWindowStyle()
    {
        bool custom = configuration.Value.Frameless;
        if (titleBar == null || appliedFrame == custom) return;
        appliedFrame = custom;
        // Keep native resize borders and Windows non-client hit testing where available.
        if (OperatingSystem.IsLinux())
            SystemDecorations = custom ? SystemDecorations.None : SystemDecorations.Full;
        else
        {
            ExtendClientAreaChromeHints = custom ? ExtendClientAreaChromeHints.NoChrome : ExtendClientAreaChromeHints.Default;
            ExtendClientAreaTitleBarHeightHint = custom ? CaptionHeight : -1;
            ExtendClientAreaToDecorationsHint = custom;
        }
        sidebarToggle.Content = custom ? frameToggle : systemToggle;
        sidebarSearch.Child = captionSearch.Child = null;
        sidebarSearch.IsVisible = !custom;
        paletteButton.Content = custom ? frameSearch : systemSearch;
        (custom ? captionSearch : sidebarSearch).Child = paletteButton;
        FitSidebar(Height - (custom ? CaptionHeight : 0));
        LayoutSidebar();
        UpdateFrameVisibility();
    }

    void UpdateFrameVisibility()
    {
        if (titleBar == null) return;
        titleBar.IsVisible = appliedFrame == true && WindowState != WindowState.FullScreen;
        resizeEdges.IsVisible = OperatingSystem.IsLinux() && titleBar.IsVisible && CanResize && WindowState == WindowState.Normal;
    }

    void AddResizeEdges()
    {
        // Undecorated Linux windows need explicit handles for the compositor's resize gesture.
        void Edge(WindowEdge edge, StandardCursorType cursor, HorizontalAlignment x, VerticalAlignment y)
        {
            var grip = new Border { HorizontalAlignment = x, VerticalAlignment = y,
                Background = Brushes.Transparent, Cursor = new Cursor(cursor) };
            bool corner = x != HorizontalAlignment.Stretch && y != VerticalAlignment.Stretch;
            if (x != HorizontalAlignment.Stretch) grip.Width = corner ? 8 : 4;
            if (y != VerticalAlignment.Stretch) grip.Height = corner ? 8 : 4;
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
                BeginResizeDrag(edge, e);
                e.Handled = true;
            };
            resizeEdges.Children.Add(grip);
        }
        Edge(WindowEdge.North, StandardCursorType.TopSide, HorizontalAlignment.Stretch, VerticalAlignment.Top);
        Edge(WindowEdge.South, StandardCursorType.BottomSide, HorizontalAlignment.Stretch, VerticalAlignment.Bottom);
        Edge(WindowEdge.West, StandardCursorType.LeftSide, HorizontalAlignment.Left, VerticalAlignment.Stretch);
        Edge(WindowEdge.East, StandardCursorType.RightSide, HorizontalAlignment.Right, VerticalAlignment.Stretch);
        Edge(WindowEdge.NorthWest, StandardCursorType.TopLeftCorner, HorizontalAlignment.Left, VerticalAlignment.Top);
        Edge(WindowEdge.NorthEast, StandardCursorType.TopRightCorner, HorizontalAlignment.Right, VerticalAlignment.Top);
        Edge(WindowEdge.SouthWest, StandardCursorType.BottomLeftCorner, HorizontalAlignment.Left, VerticalAlignment.Bottom);
        Edge(WindowEdge.SouthEast, StandardCursorType.BottomRightCorner, HorizontalAlignment.Right, VerticalAlignment.Bottom);
    }
}
