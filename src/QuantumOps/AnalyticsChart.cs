using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static QuantumOps.BuildStatistics;

namespace QuantumOps;

partial class MainWindow
{
    Border TrendChart(AnalyticsSnapshot snapshot)
    {
        const double plotHeight = 134;
        const string success = "#087253", failed = "#AC3041";
        int mode = measure.SelectedIndex;
        var buckets = snapshot.Trend;
        var title = mode switch { 1 => "Failure rate", 2 => "Median build time", _ => "Build outcomes" };
        var legend = mode switch
        {
            1 => Label($"Overall  {Rate(snapshot.Current.FailureRate)}", 13, failed, true),
            2 => Label($"Overall  {Duration(snapshot.Current.MedianMs)}", 13, Accent, true),
            _ => Label($"{snapshot.Current.Succeeded} finished    ·    {snapshot.Current.Failed} failed", 13, Muted)
        };
        var heading = LineUp("*,Auto", Label(title, 18, Ink, true), legend);
        var peak = mode switch
        {
            1 => 100d,
            2 => buckets.Max(b => b.Stats.MedianMs ?? 0),
            _ => buckets.Max(b => b.Stats.Decided)
        };
        if (peak <= 0 || (mode == 1 && snapshot.Current.Decided == 0))
        {
            var text = mode == 2 ? "No successful builds with timing data." : "No finished or failed builds in this selection.";
            return Box(Stack(false, 20, heading, Label(text, 14, Muted)), "White", new(18), 10);
        }

        var bars = new Grid { Height = plotHeight };
        foreach (var bucket in buckets)
        {
            var s = bucket.Stats;
            var segments = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 38 };
            void Segment(double value, string color)
            {
                if (value <= 0) return;
                segments.Children.Add(new Border { Background = Color(color), Height = plotHeight * value / peak,
                    CornerRadius = segments.Children.Count == 0 ? new(3, 3, 0, 0) : new(0) });
            }
            if (mode == 1 && s.FailureRate is { } percent)
            {
                if (percent == 0) segments.Children.Add(new Border { Background = Color(success), Height = 2 });
                else Segment(percent, failed);
            }
            else if (mode == 2) Segment(s.MedianMs ?? 0, Accent);
            else if (mode == 0) { Segment(s.Failed, failed); Segment(s.Succeeded, success); }
            var cell = new Border { Child = segments, Background = Brushes.Transparent, Padding = new(2, 0) };
            var text = $"{bucket.Label} · {s.Total} builds\n{s.Succeeded} finished · {s.Failed} failed · {s.Canceled} canceled\n" +
                $"Failure rate {Rate(s.FailureRate)} · Median {Duration(s.MedianMs)}";
            ToolTip.SetTip(cell, text);
            AutomationProperties.SetName(cell, text);
            Grid.SetColumn(cell, bars.ColumnDefinitions.Count);
            bars.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            bars.Children.Add(cell);
        }
        var grid = new Grid { Height = plotHeight };
        foreach (var edge in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
            grid.Children.Add(new Border { Height = 1, Background = Color(Line), VerticalAlignment = edge });
        grid.Children.Add(bars);
        string Tick(double value) => mode switch { 1 => Rate(value), 2 => Duration(value), _ => $"{value:0.#}" };
        var axis = new Grid { Height = plotHeight };
        foreach (var (n, edge) in new[] { (peak, VerticalAlignment.Top), (peak / 2, VerticalAlignment.Center),
            (0d, VerticalAlignment.Bottom) })
        {
            var tick = Label(Tick(n), 11, Muted);
            tick.VerticalAlignment = edge;
            tick.HorizontalAlignment = HorizontalAlignment.Right;
            axis.Children.Add(tick);
        }
        var dates = new Grid();
        foreach (var (date, align) in new[] { (snapshot.Start, HorizontalAlignment.Left),
            (buckets[buckets.Length / 2].Start, HorizontalAlignment.Center), (snapshot.End, HorizontalAlignment.Right) })
        {
            var tick = Label($"{date:MMM d}", 12, Muted);
            tick.HorizontalAlignment = align;
            dates.Children.Add(tick);
        }
        var interval = Days == 90 ? "3-day groups" : "Daily";
        var key = mode switch
        {
            1 => Label("Green marks 0% · Gaps mean no results", 12, Muted),
            2 => Label("Successful builds with Expo timing data", 12, Muted),
            _ => (Control)Stack(true, 12, Label("● Finished", 12, success, true), Label("● Failed", 12, failed, true))
        };
        var footer = LineUp("*,Auto", key, Label($"{interval} · Hover for details", 12, Muted));
        return Box(Stack(false, 10, heading, LineUp("62,*", axis, grid), LineUp("62,*", new Border(), dates),
            footer), "White", new(18), 10);
    }
}
