using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace BuildFinch;

partial class MainWindow
{
    void MaintenanceSettings(Button from)
    {
        var current = monitor.Options.Maintenance;
        var start = new TextBox { Text = current?.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "22:00", MaxLength = 5 };
        var end = new TextBox { Text = current?.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "06:00", MaxLength = 5 };
        AutomationProperties.SetName(start, "Maintenance start");
        AutomationProperties.SetName(end, "Maintenance end");
        var warning = Description("");
        var cancel = ActionButton("Cancel");
        var remove = ActionButton("Clear schedule");
        remove.IsEnabled = current != null;
        var save = ActionButton("Save schedule", primary: true);
        void Apply(MaintenanceWindow? window)
        {
            monitor.Schedule(window);
            if (monitor.Warning == null) HideDetails();
            else warning.Text = monitor.Warning;
        }
        cancel.Click += (_, _) => HideDetails();
        remove.Click += (_, _) => Apply(null);
        save.Click += (_, _) =>
        {
            if (!TimeOnly.TryParseExact(start.Text, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var a) ||
                !TimeOnly.TryParseExact(end.Text, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var b) || a == b)
            {
                warning.Text = "Enter two different times in 24-hour format, such as 22:00 and 06:00.";
                return;
            }
            Apply(new(a, b));
        };
        ShowOverlay(Stack(false, 12, Label("Daily maintenance", 22, Ink, true),
            Description("Mute alerts for all services during these local hours every day. Overnight windows are supported. Checks continue."),
            LineUp("*,*", Stack(false, 5, Label("Start"), start), Stack(false, 5, Label("End"), end)),
            warning, Stack(true, 8, cancel, remove, save)), cancel, from, 530);
    }

    static Control PeriodSummary(ServiceHour[] hours)
    {
        var now = DateTimeOffset.UtcNow;
        int[] lengths = [24, 168, 720];
        string[] captions = ["24 hours", "7 days", "30 days"];
        var content = Stack(false, 8);
        var period = Filter(126, captions);
        AutomationProperties.SetName(period, "Response chart period");
        period.SelectedIndex = 0;
        Control Metric(int index)
        {
            var samples = ServiceHour.Period(hours, now, lengths[index]);
            long count = samples.Sum(h => (long)h.Count);
            var value = count == 0 ? "No samples" : $"{samples.Sum(h => (double)h.Success) / count:P1} uptime";
            return Box(Stack(false, 4, Label(captions[index], 13, Muted), Label(value, 15, Ink, true),
                Label($"{count:N0} checks", 12, Muted)), "#EFF2F6", new(12), 8);
        }
        void Render()
        {
            if (period.SelectedIndex < 0) return;
            content.Children.Clear();
            int length = lengths[period.SelectedIndex], step = length == 24 ? 1 : length == 168 ? 6 : 24;
            long first = ServiceHour.Index(now) - length + 1;
            var buckets = ServiceHour.Period(hours, now, length).GroupBy(h => (h.Hour - first) / step)
                .ToDictionary(g => g.Key, g => (Count: g.Sum(h => (long)h.Responses), Ms: g.Sum(h => (double)h.TotalMs)));
            double peak = Math.Max(0, buckets.Values.Where(b => b.Count > 0).Select(b => b.Ms / b.Count).DefaultIfEmpty().Max());
            var chart = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1, Columns = length / step, Height = 78 };
            for (int i = 0; i < length / step; i++)
            {
                var bucket = buckets.GetValueOrDefault(i);
                double mean = bucket.Count == 0 ? 0 : bucket.Ms / bucket.Count;
                var bar = new Border
                {
                    Background = Color(bucket.Count == 0 ? "#CFD9DF" : "#087253"),
                    Height = bucket.Count == 0 ? 3 : Math.Clamp(74 * mean / Math.Max(1, peak), 4, 74),
                    VerticalAlignment = VerticalAlignment.Bottom, Margin = new(2, 0), CornerRadius = new(3)
                };
                var at = new DateTimeOffset((first + i * step) * TimeSpan.TicksPerHour, TimeSpan.Zero);
                var message = bucket.Count > 0 ? $"{mean:N0} ms · {bucket.Count} responses" : "No HTTP responses";
                ToolTip.SetTip(bar, $"{at.LocalDateTime:g} · {message}");
                chart.Children.Add(bar);
            }
            content.Children.Add(chart);
            content.Children.Add(Description(!buckets.Values.Any(b => b.Count > 0) ? "No HTTP responses during this period." : $"Mean HTTP response · {step}h intervals up to the current hour · peak {peak:N0} ms. Gray marks indicate no responses. Uptime uses recorded checks only."));
        }
        period.SelectionChanged += (_, _) => Render();
        Render();
        return Stack(false, 10, LineUp("*,*,*", Metric(0), Metric(1), Metric(2)),
            LineUp("*,Auto", Label("Response time by period", 15, Ink, true), period), content);
    }
}
