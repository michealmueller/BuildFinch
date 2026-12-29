using Avalonia.Controls;
using System.Text.Json;

namespace BuildFinch;

record Incident(DateTimeOffset Start, DateTimeOffset? End, int Failures, string Reason, string Note = "", bool Maintenance = false)
{
    public double Minutes(DateTimeOffset now) => Math.Max(0, ((End ?? now) - Start).TotalMinutes);

    public static Incident[] Observe(MonitoredService service, ServiceReading result, bool muted)
    {
        var rows = service.Incidents;
        if (service.Outage == null && result.Up) return rows;
        var current = rows.FirstOrDefault();
        if (current?.End != null || current == null)
            current = new(service.Outage?.FirstFailure ?? result.At, null, service.Outage?.Failures ?? 0,
                service.Latest is { Up: false } last ? last.Result : result.Result, Maintenance: muted);
        else rows = rows.Skip(1).ToArray();
        current = result.Up ? current with { End = result.At } :
            current with { Failures = current.Failures + 1, Maintenance = current.Maintenance || muted };
        return [current, .. rows.Take(99)];
    }

    public static double? Mttr(IEnumerable<Incident> rows) =>
        rows.Where(r => r.End.HasValue).Select(r => (double?)r.Minutes(default)).Average();
}

record MaintenanceEntry(DateTimeOffset At, string Event);

partial class MainWindow
{
    void IncidentHistory(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var export = ActionButton("Save incident report");
        var services = monitor.Options.Services;
        var maintenance = monitor.Options.MaintenanceLog;
        var rows = services.SelectMany(s => s.Incidents.Select(i => (Service: s, Row: i)))
            .OrderByDescending(x => x.Row.Start).ToArray();
        var message = Description("Snapshot includes service names and notes. Keep credentials out of notes and exports.");
        var count = Label(Incident.Mttr(rows.Select(x => x.Row)) is { } avg ?
            $"{rows.Length} incidents · mean recovery {avg:N1} min" : $"{rows.Length} incidents · no recoveries", 16, Ink, true);
        var log = Stack(false, 8);
        var page = 0;
        var previous = ActionButton("Newer");
        var next = ActionButton("Older");
        var index = Label("");
        void Draw()
        {
            log.Children.Clear();
            previous.IsEnabled = page > 0;
            next.IsEnabled = (page + 1) * 10 < rows.Length;
            index.Text = $"Page {page + 1}";
            foreach (var (service, row) in rows.Skip(page * 10).Take(10))
            {
                var note = new TextBox { Text = row.Note, MaxLength = 500, Watermark = "Incident note" };
                var save = ActionButton("Save note");
                save.Click += (_, _) =>
                {
                    var text = note.Text?.Trim() ?? "";
                    if (!monitor.UpdateNote(service.Url, row.Start, text))
                    {
                        message.Text = "Could not save. Reopen the incident history and retry.";
                        return;
                    }
                    int i = Array.FindIndex(rows, x => x.Service.Url == service.Url && x.Row.Start == row.Start);
                    rows[i] = (service, row with { Note = text });
                    message.Text = "Note saved locally.";
                };
                var end = row.End is { } recovered ? $"Recovered {recovered.LocalDateTime:g}" : "Ongoing";
                log.Children.Add(Box(Stack(false, 6, Label(service.Name, 16, Ink, true),
                    Description($"{row.Start.LocalDateTime:g} · {row.Reason} → {end}\n{row.Minutes(DateTimeOffset.UtcNow):N1} min · {row.Failures} failures" +
                        (row.Maintenance ? " · muted during incident" : "")), LineUp("*,Auto", note, save)), "#EFF2F6", new(12), 8));
            }
        }
        previous.Click += (_, _) => { page--; Draw(); };
        next.Click += (_, _) => { page++; Draw(); };
        Draw();
        export.Click += async (_, _) =>
        {
            export.IsEnabled = false;
            try
            {
                var path = await pickFile(new() { Title = "Save incident report", SuggestedFileName = "incidents.json", DefaultExtension = "json", ShowOverwritePrompt = true });
                if (path == null) return;
                var now = DateTimeOffset.UtcNow;
                var data = new { Generated = now, MttrMinutes = Incident.Mttr(rows.Select(x => x.Row)), Maintenance = maintenance,
                    Incidents = rows.Select(x => new { x.Service.Name, Incident = x.Row, Minutes = x.Row.Minutes(now) }) };
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
                message.Text = "Saved incident report.";
            }
            catch (Exception) { message.Text = "Could not save the incident report."; }
            finally { export.IsEnabled = true; }
        };
        ShowOverlay(new ScrollViewer { Content = Stack(false, 10, LineUp("*,Auto", Label("Incident history", 22, Ink, true), close), count,
            Description("Elapsed time between observed failure and recovery includes pauses and time away. Mean recovery excludes open incidents."),
            FindingsGroup("Maintenance history", Description(maintenance.Length == 0 ? "No events recorded." :
                string.Join("\n", maintenance.Select(m => $"{m.At.LocalDateTime:g} · {m.Event}"))), false),
            message, export, Stack(true, 8, previous, index, next), log) }, close, from, 650);
    }
}
