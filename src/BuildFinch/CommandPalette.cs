using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    sealed record Command(string Title, string Hint, string Icon, string Keywords, Action Run)
    {
        public bool Matches(string? filter) => (filter ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => $"{Title} {Keywords}".Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    void FocusBuildSearch()
    {
        if (!Allowed(Section.Builds)) return;
        if (current == Section.Favorites)
        {
            favoriteSearch.Focus();
            favoriteSearch.SelectAll();
        }
        else
        {
            navigate(Section.Builds);
            search.Focus();
            search.SelectAll();
        }
    }

    IEnumerable<Command> Commands()
    {
        foreach (var d in Destinations.Where(d => (inExpo || !ExpoPage(d.Page)) && Allowed(d.Page)))
            yield return new(DestinationTitle(d), d.Shortcut, d.Icon, d.Group + " page " + DestinationTitle(d), () => navigate(d.Page));
        foreach (var tool in Tools(openExpo, openLocalTool))
            yield return new(tool.Name, "Tool", tool.Icon, tool.Summary, tool.Open);
        yield return new("Toggle sidebar", $"{ModKey}+B", PanelIcon, "collapse expand navigation", ToggleSidebar);
        if (!inExpo) yield break;
        if (Allowed(Section.Builds)) yield return new("Search builds", $"{ModKey}+F", SearchIcon, "find version", () =>
        {
            navigate(Section.Builds);
            search.Focus();
            search.SelectAll();
        });
        yield return new("Refresh builds", $"{ModKey}+R", RefreshIcon, "reload reconnect sync", () => _ = Load(false));
        if (api is ExpoClient expo && switchProject != null)
            yield return new("Switch project", "Expo", SwitchIcon, "select change app account", () =>
                OpenProjectPicker(expo, switchProject));
        if (Allowed(Section.Builds)) yield return new("Saved filters", "Builds", "M3 4H21L14 12V19L10 21V12Z", "preset", () =>
        {
            navigate(Section.Builds);
            ShowFilters(savedFilters);
        });
        if (builds.Count + older.Count >= 2)
            yield return new("Compare builds", "Builds", "M8 4L4 8L8 12 M4 8H20 M16 12L20 16L16 20 M4 16H20",
                "diff versions", () =>
                {
                    navigate(Section.Builds);
                    if (compare.IsEnabled) ShowComparison(compare);
                });
        yield return new("Startup & offline", "Settings", "M12 2V12 M6 5A9 9 0 1 0 18 5", "login cache tray", () =>
            ShowStartupOptions(paletteButton));
    }

    void ShowCommands()
    {
        if (!sidebar.IsEnabled || overlay.IsVisible || closing || quitting) return;
        CloseDrawer();
        var input = new TextBox { Watermark = "Search pages and actions", MaxLength = 100, FontSize = 16,
            CornerRadius = new(8), Padding = new(12, 10) };
        AutomationProperties.SetName(input, "Command search");
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var results = new StackPanel { Spacing = 3 };
        var viewer = new ScrollViewer { Content = results, MaxHeight = 339 };
        var options = Commands().ToArray();
        var matches = options;
        int index = 0;
        void Select(int next)
        {
            if (matches.Length == 0) return;
            index = (next + matches.Length) % matches.Length;
            for (var i = 0; i < matches.Length; i++)
            {
                var b = (Button)results.Children[i];
                b.Background = i == index ? Color("#E6F0FF") : Brushes.Transparent;
                if (i == index) b.BringIntoView();
            }
            AutomationProperties.SetHelpText(input, matches[index].Title);
        }
        void Execute(Command command)
        {
            HideDetails();
            command.Run();
        }
        void Filter()
        {
            matches = options.Where(c => c.Matches(input.Text)).ToArray();
            results.Children.Clear();
            viewer.Offset = default;
            if (matches.Length == 0)
            {
                results.Children.Add(EmptyCard("No matching commands."));
                AutomationProperties.SetHelpText(input, "No matching commands");
                return;
            }
            foreach (var option in matches)
            {
                var button = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new(13, 9), BorderThickness = new(0), CornerRadius = new(7),
                    Content = LineUp("Auto,*,Auto", SideIcon(option.Icon, Accent), Label(option.Title, 14, Ink, true),
                        Label(option.Hint, 12, Muted))
                };
                AutomationProperties.SetName(button, "Run " + option.Title);
                button.Click += (_, _) => Execute(option);
                results.Children.Add(button);
            }
            Select(0);
        }
        input.TextChanged += (_, _) => Filter();
        input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.Up or Key.Enter)) return;
            e.Handled = true;
            if (e.Key == Key.Enter)
            {
                if (matches.Length > 0) Execute(matches[index]);
            }
            else Select(index + (e.Key == Key.Down ? 1 : -1));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Filter();
        var header = Stack(false, 12, LineUp("*,Auto", Label("Quick search", 21, Ink, true), close), input);
        header.Margin = new(0, 0, 0, 12);
        var help = Label("↑ ↓   Select       Enter   Open       Esc   Close", 12, Muted);
        help.Margin = new(0, 14, 0, 0);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(help, Dock.Bottom);
        ShowOverlay(new DockPanel { Children = { header, help, viewer } }, close, paletteButton, 590);
        input.Focus();
    }
}
