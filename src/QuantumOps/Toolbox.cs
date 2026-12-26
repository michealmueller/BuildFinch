using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;

namespace QuantumOps;

partial class MainWindow
{
    record Tool(string Id, string Name, string Summary, string Icon, Action Open);

    IEnumerable<Tool> Tools(Action openExpo, Action<Func<Action, Control>> openLocal)
    {
        yield return new("expo", "Expo", "Browse mobile builds, downloads, analytics and costs.",
            SwitchIcon, openExpo);
        yield return new("monitor", "Service Monitor", "Track HTTP health, response times and TLS certificate expiry.",
            "M2 12H7L10 4L14 20L17 12H22", () => openLocal(ServiceMonitorView));
        yield return new("time", "Timestamp converter", "Convert Unix seconds or milliseconds to UTC and local time.",
            "M12 2A10 10 0 1 1 12 22A10 10 0 1 1 12 2 M12 6V12L16 14", () => openLocal(TimestampConverter));
    }

    Control Toolbox(Action openExpo, Action<Func<Action, Control>> openLocal)
    {
        var tools = Tools(openExpo, openLocal).ToArray();
        var filter = new TextBox { Watermark = "Search tools", MaxLength = 100, Padding = new(14, 10) };
        AutomationProperties.SetName(filter, "Search tools");
        var cards = new StackPanel { Spacing = 12 };
        var message = Description("");
        var body = Stack(false, 18, Label("QUANTUMOPS", 13, Accent, true), Label("Home", 30, Ink, true),
            filter, cards, message);
        body.MaxWidth = 840;
        body.Margin = new(36);
        var view = new ScrollViewer { Content = body };
        view.KeyDown += (_, e) =>
        {
            if (e.Key == Key.K && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
            {
                filter.Focus();
                filter.SelectAll();
                e.Handled = true;
            }
        };
        Tool? first = null;
        void Draw()
        {
            cards.Children.Clear();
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
                    var open = ActionButton("Open " + tool.Name, primary: true);
                    open.Click += (_, _) => tool.Open();
                    var favorite = ActionButton(group.Key ? "Unpin" : "Pin");
                    AutomationProperties.SetName(favorite, $"{AutomationProperties.GetName(favorite)} {tool.Name}");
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
                    cards.Children.Add(Box(LineUp("Auto,*,Auto,Auto", icon,
                        Stack(false, 5, Label(tool.Name, 18, Ink, true), Description(tool.Summary)), favorite, open),
                        "White", new(22), 14));
                }
            }
            message.Text = first == null ? "No matching tools. Try another search." : configuration.Warning ?? "";
        }
        filter.TextChanged += (_, _) => Draw();
        filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && first != null) { e.Handled = true; first.Open(); }
        };
        view.AttachedToVisualTree += (_, _) => filter.Focus();
        Draw();
        return view;
    }
}
