using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace BuildFinch;

partial class MainWindow
{
    record Tool(string Id, string Name, string Summary, string Icon, Action Open);

    static Button ToolIconButton(string name, string path, bool filled = false)
    {
        var icon = StrokeIcon(path, filled ? Accent : Muted);
        if (filled) icon.Fill = Color(Accent);
        var button = SideButton(name);
        button.Width = button.Height = 36;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Cursor = new Cursor(StandardCursorType.Hand);
        button.Content = new Viewbox { Width = 18, Height = 18, Child = icon };
        return button;
    }

    IEnumerable<Tool> Tools(Action openExpo, Action<Func<Action, Control>> openLocal)
    {
        yield return new("expo", "Expo", "Browse mobile builds, downloads, analytics and costs.",
            SwitchIcon, openExpo);
        yield return new("inspect", "Artifact inspector", "Inspect APK, AAB and IPA metadata, permissions and architectures offline.",
            "M3 7L12 2L21 7V17L12 22L3 17Z M3 7L12 12L21 7 M12 12V22", () => openLocal(home => FileTool(home, true)));
        yield return new("verify", "File verification", "Calculate SHA-256, check a checksum list or verify a detached signature.",
            "M12 2L21 6V12Q21 18 12 22Q3 18 3 12V6Z M7 12L11 16L17 9", () => openLocal(home => FileTool(home, false)));
        yield return new("monitor", "Service Monitor", "Track HTTP health, response times and TLS certificate expiry.",
            "M2 12H7L10 4L14 20L17 12H22", () => openLocal(ServiceMonitorView));
        yield return new("network", "Network Diagnostics", "Test a site’s DNS, proxy route and HTTPS response.",
            "M2 8Q12 -1 22 8M5 12Q12 5 19 12M8 16Q12 12 16 16M11 20H13", () => openLocal(NetworkDiagnostics));
        yield return new("domain", "Domain Health", "Inspect DNS, email policies, HTTPS certificates and IP reputation.",
            "M2 12A10 10 0 1 1 22 12A10 10 0 1 1 2 12M2 12H22M12 2Q4 12 12 22Q20 12 12 2", () => openLocal(DomainHealthView));
        yield return new("time", "Timestamp converter", "Convert between Unix seconds or milliseconds, UTC and local time.",
            "M12 2A10 10 0 1 1 12 22A10 10 0 1 1 12 2 M12 6V12L16 14", () => openLocal(TimestampConverter));
    }

    Control Toolbox(Action openExpo, Action<Func<Action, Control>> openLocal)
    {
        var tools = Tools(openExpo, openLocal).ToArray();
        var searchIcon = SideIcon(SearchIcon, Muted);
        searchIcon.Margin = new(12, 0, 0, 0);
        searchIcon.IsHitTestVisible = false;
        var filter = new TextBox
        {
            Watermark = "Search tools", MaxLength = 100, Padding = new(10, 10),
            InnerLeftContent = searchIcon
        };
        AutomationProperties.SetName(filter, "Search tools");
        var shortcut = Box(Label(ModKey + "+F", 11, Muted, true), "#EFF2F6", new(7, 3), 5);
        shortcut.VerticalAlignment = VerticalAlignment.Center;
        shortcut.Margin = new(0, 0, 10, 0);
        shortcut.IsHitTestVisible = false;
        var clear = ToolIconButton("Clear search", "M5 5L19 19M19 5L5 19");
        clear.IsVisible = false;
        clear.Click += (_, _) =>
        {
            filter.Text = "";
            filter.Focus();
        };
        filter.InnerRightContent = new Grid { Children = { shortcut, clear } };
        var hoverShadow = BoxShadows.Parse("0 4 14 -3 #30051310");
        var cards = new StackPanel { Spacing = 12 };
        var message = Description("");
        var body = Stack(false, 18, Label(HubName, 30, Ink, true));
        if (PrivateSession.Enabled) body.Children.Add(Label("Session only · Quit to discard session data", 15, Accent, true));
        if (configuration.Value.ShowHome && configuration.Value.DismissedRelease != AppPreferences.Version)
        {
            var dismiss = ActionButton("Dismiss");
            ToolTip.SetTip(dismiss, "Hide this summary until the next release. Find it again in About.");
            var news = Box(LineUp("*,Auto", Stack(false, 5,
                Label($"What’s new in {AppPreferences.Version}", 16, Ink, true),
                Description(ReleaseHighlights)), dismiss), "#E1F7EE", new(20, 14), 12);
            dismiss.Click += (_, _) =>
            {
                configuration.Save(configuration.Value with { DismissedRelease = AppPreferences.Version });
                news.IsVisible = false;
                message.Text = configuration.Warning ?? "";
                filter.Focus();
            };
            body.Children.Add(news);
        }
        var operations = OperationsPanel(tools);
        body.Children.Add(operations.Panel);
        body.Children.Add(filter);
        body.Children.Add(cards);
        body.Children.Add(message);
        body.MaxWidth = 840;
        body.Margin = new(36);
        var view = new ScrollViewer { Content = body };
        view.KeyDown += (_, e) =>
        {
            if (e.Key == Key.F && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
            {
                filter.Focus();
                filter.SelectAll();
                e.Handled = true;
            }
        };
        var activityLabels = new Dictionary<string, TextBlock>();
        void UpdateCards()
        {
            operations.Refresh();
            if (activityLabels.TryGetValue("expo", out var queue))
            {
                int active = downloads.Jobs.Count;
                queue.Text = active == 1 ? "1 in queue" : $"{active} in queue";
                queue.IsVisible = active > 0;
            }
            if (activityLabels.TryGetValue("monitor", out var health))
            {
                var services = monitor.Options.Services;
                var active = services.Where(s => !s.Paused).ToArray();
                int down = active.Count(s => s.State == "Down"), slow = active.Count(s => s.State == "Slow");
                health.Text = monitor.Checking ? "Checking…" : active.Length == 0 ? "Paused" :
                    down > 0 ? $"{down} down" : slow > 0 ? $"{slow} slow" :
                    active.Any(s => s.Latest == null) ? "Pending" : $"{active.Length} healthy";
                health.Foreground = Color(down > 0 ? "#AC3041" : slow > 0 ? "#98362D" :
                    active.Length == 0 || monitor.Checking ? Muted : "#087253");
                health.IsVisible = services.Length > 0;
            }
        }
        view.AttachedToVisualTree += (_, _) =>
        {
            monitor.Changed += UpdateCards;
            watches.Changed += UpdateCards;
            downloads.Changed += UpdateCards;
            UpdateCards();
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            monitor.Changed -= UpdateCards;
            watches.Changed -= UpdateCards;
            downloads.Changed -= UpdateCards;
        };
        Tool? first = null;
        void Draw()
        {
            cards.Children.Clear();
            activityLabels.Clear();
            clear.IsVisible = !string.IsNullOrEmpty(filter.Text);
            operations.Panel.IsVisible = !clear.IsVisible;
            shortcut.IsVisible = !clear.IsVisible;
            first = null;
            var pins = configuration.Value.PinnedTools ?? [];
            var words = (filter.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var group in tools.Where(t => words.All(word =>
                $"{t.Name} {t.Summary}".Contains(word, StringComparison.OrdinalIgnoreCase)))
                .GroupBy(t => pins.Contains(t.Id)).OrderByDescending(g => g.Key))
            {
                cards.Children.Add(Label(group.Key ? "Favorite tools" : "Tools", 15, Muted, true));
                foreach (var tool in group)
                {
                    first ??= tool;
                    var open = ActionButton("Open", primary: true);
                    open.Width = 84;
                    open.Height = 36;
                    open.HorizontalContentAlignment = HorizontalAlignment.Center;
                    AutomationProperties.SetName(open, $"Open {tool.Name}");
                    open.Click += (_, _) => tool.Open();
                    var favorite = ToolIconButton($"{(group.Key ? "Unpin" : "Pin")} {tool.Name}",
                        "M7 3H17L16 5V10L20 14V15H4V14L8 10V5ZM12 15V22", group.Key);
                    favorite.Click += (_, _) =>
                    {
                        configuration.Save(configuration.Value with
                        {
                            PinnedTools = group.Key ? pins.Except([tool.Id]).ToArray() : [.. pins, tool.Id]
                        });
                        Draw();
                    };
                    var icon = Box(SideIcon(tool.Icon, Accent), "#EFF4FC", new(13), 12);
                    icon.VerticalAlignment = VerticalAlignment.Center;
                    var title = Stack(true, 14, Label(tool.Name, 18, Ink, true));
                    if (tool.Id is "expo" or "monitor")
                    {
                        var status = Label("", 13, "#087253", true);
                        activityLabels[tool.Id] = status;
                        title.Children.Add(status);
                    }
                    var card = Box(LineUp("Auto,*,Auto,Auto", icon,
                        Stack(false, 5, title, Description(tool.Summary)), favorite, open),
                        "White", new(21), 14);
                    card.Cursor = new Cursor(StandardCursorType.Hand);
                    card.BorderThickness = new(1);
                    card.Transitions = [new Avalonia.Animation.DoubleTransition
                        { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
                    card.PointerPressed += (_, _) => card.Opacity = .88;
                    card.PointerReleased += (_, _) => card.Opacity = 1;
                    card.PointerCaptureLost += (_, _) => card.Opacity = 1;
                    card.PointerEntered += (_, _) =>
                    {
                        card.BorderBrush = Color(Palette.Mint);
                        card.BoxShadow = hoverShadow;
                    };
                    card.PointerExited += (_, _) =>
                    {
                        card.Opacity = 1;
                        card.BorderBrush = null;
                        card.BoxShadow = default;
                    };
                    card.Tapped += (_, e) =>
                    {
                        if (e.Source is Visual source && !source.GetSelfAndVisualAncestors().OfType<Button>().Any())
                            tool.Open();
                    };
                    cards.Children.Add(card);
                }
            }
            UpdateCards();
            message.Text = first == null ? "No matching tools. Try DNS, uptime or timestamp." : configuration.Warning ?? "";
        }
        filter.TextChanged += (_, _) => Draw();
        filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && filter.IsFocused && first != null) { e.Handled = true; first.Open(); }
        };
        view.AttachedToVisualTree += (_, _) => filter.Focus();
        Draw();
        return view;
    }
}
