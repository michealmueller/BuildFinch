using Avalonia.Controls;
using System.Text.Json;

namespace BuildFinch;

partial class MainWindow
{
    void AvailabilityReport(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var period = Filter(170, "Weekly · 7 days", "Monthly · 30 days");
        period.SelectedIndex = 0;
        var preview = Stack(false, 9);
        var actions = Stack(true, 8);
        var feedback = Description("");
        var now = DateTimeOffset.UtcNow;
        var services = monitor.Options.Services;
        void Draw()
        {
            var days = period.SelectedIndex == 0 ? 7 : 30;
            var rows = AvailabilityRow.Create(services, now, days);
            preview.Children.Clear();
            actions.Children.Clear();
            if (rows.Length == 0) preview.Children.Add(Description("Add a monitored service to create a report."));
            foreach (var group in rows.Chunk(3))
                preview.Children.Add(Box(Stack(false, 4, Label(group[0].Service, 16, Ink, true),
                    Description(string.Join("\n", group.Select(r => r.Summary)))), "#EFF2F6", new(12), 8));
            foreach (var format in new[] { "CSV", "JSON", "PDF" })
            {
                var save = ActionButton("Save " + format);
                save.IsEnabled = rows.Length > 0;
                actions.Children.Add(save);
                save.Click += async (_, _) =>
                {
                    actions.IsEnabled = period.IsEnabled = false;
                    try
                    {
                        var ext = format.ToLowerInvariant();
                        var path = await pickFile(new() { Title = "Export availability", DefaultExtension = ext,
                            SuggestedFileName = $"availability-{days}d.{ext}", ShowOverwritePrompt = true });
                        if (path == null) return;
                        if (format == "PDF")
                            await File.WriteAllBytesAsync(path, AvailabilityRow.Pdf($"Sampled availability / {days} days", now,
                                rows.Select(r => (r.Service, r.Summary))));
                        else await File.WriteAllTextAsync(path, format == "CSV" ? AvailabilityRow.Csv(rows, now, days) :
                            JsonSerializer.Serialize(new { Generated = now, Days = days, Services = rows }, new JsonSerializerOptions { WriteIndented = true }));
                        feedback.Text = $"Saved {format} report.";
                    }
                    catch (Exception) { feedback.Text = "Could not save report. Check the destination."; }
                    finally { actions.IsEnabled = period.IsEnabled = true; }
                };
            }
        }
        period.SelectionChanged += (_, _) => Draw();
        Draw();
        ShowOverlay(new ScrollViewer { Content = Stack(false, 10, LineUp("*,Auto", Label("Availability reports", 22, Ink, true), close),
            Description("Rolling hours include the current hour. Compare equal halves using recorded checks only. Exports include service names and omit URLs and notes."),
            period, actions, feedback, preview) }, close, from, 660);
    }
}
