using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    static Expander FindingsGroup(string heading, Control content, bool open = true) => new()
    {
        Header = heading, Content = content, IsExpanded = open,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };

    static string FindingColor(FindingLevel level) => level switch
    {
        FindingLevel.Failed => "#AC3041", FindingLevel.Warning => "#98600C",
        FindingLevel.Passed => "#087253", _ => Muted
    };

    void ShowFindings(StackPanel panel, DomainFinding[] rows, TextBlock feedback)
    {
        panel.Children.Clear();
        foreach (var group in rows.GroupBy(r => r.Section))
        {
            var content = Stack(false, 8);
            foreach (var row in group)
            {
                var item = Stack(false, 6, LineUp("*,Auto", Label(row.Check, 15, Ink, true),
                    Label(row.Status, 14, FindingColor(row.Level), true)));
                if (row.Records is { Length: > 0 } records)
                {
                    foreach (var record in records)
                    {
                        var copy = ActionButton("Copy value");
                        copy.Click += async (_, _) =>
                        {
                            var ok = await CopyText(record.Value);
                            feedback.Text = ok ? "Raw DNS value copied. Clipboard history may retain it." : "Clipboard unavailable.";
                        };
                        item.Children.Add(LineUp("*,Auto", Value($"{record.Value}  ·  TTL {record.Ttl}s"), copy));
                    }
                }
                else if (row.Check == "Certificate chain")
                    item.Children.Add(FindingsGroup("View certificates", Value(row.Detail), false));
                else item.Children.Add(Value(row.Detail));
                content.Children.Add(Box(item, "White", new(14, 10), 9));
            }
            int issues = group.Count(r => r.Level is FindingLevel.Warning or FindingLevel.Failed);
            string heading = $"{group.Key}  ·  {group.Count()} checks" + (issues > 0 ? $"  ·  {issues} to review" : "");
            panel.Children.Add(FindingsGroup(heading, content, group.Key != "DNS" || issues > 0));
        }
        static SelectableTextBlock Value(string value) => new()
        {
            Text = value, FontSize = 14, Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap
        };
    }

    static void ShowSummary(StackPanel panel, DomainFinding[] rows)
    {
        panel.Children.Clear();
        if (rows.Length == 0) return;
        var metrics = new WrapPanel();
        foreach (var level in Enum.GetValues<FindingLevel>())
        {
            var label = Label($"{rows.Count(r => r.Level == level)} {level}", 14, FindingColor(level), true);
            label.Margin = new(0, 4, 20, 4);
            metrics.Children.Add(label);
        }
        var summary = Stack(false, 7, Label("Overview", 18, Ink, true), metrics);
        foreach (var issue in rows.Where(r => r.Level is FindingLevel.Warning or FindingLevel.Failed)
                     .OrderByDescending(r => r.Level).Take(3))
        {
            var advice = issue.Records != null ? "Compare resolver results and cache lifetimes." :
                issue.Check == "HTTPS" ? "Review the HTTP response and server configuration." : issue.Detail.Split('\n')[0];
            summary.Children.Add(Description($"{issue.Check} · {advice}"));
        }
        panel.Children.Add(Box(summary, "White", new(18), 12));
    }
}
