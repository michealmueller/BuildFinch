using Avalonia.Controls;
using Avalonia.Media;

namespace QuantumOps;

static class ReleaseReport
{
    // Allow only explicit public notes and release metadata. Never serialize the review or build.
    public static string StoreText(ReleaseGroup group, ReleaseReview review) =>
        string.IsNullOrWhiteSpace(review.Notes) ? $"Version {group.Version}" : review.Notes.Trim();

    public static string Summary(ReleaseGroup group, ReleaseReview review, DateTimeOffset now)
    {
        var lines = new List<string>
        {
            $"Version {group.Version} · {group.Environment}",
            $"Generated {now.UtcDateTime:u} · {group.State}",
            $"Testing · {review.Status} · {review.Steps.Count(s => s.Done)}/{review.Steps.Length} checks complete"
        };
        void Platform(string name, Build? build)
        {
            if (build == null) { lines.Add($"{name} · Missing in loaded builds"); return; }
            var artifact = build.IsExpired ? "Expired" : build.Available ? build.FileType?.ToUpperInvariant() : "Unavailable";
            var until = build.ExpirationDate is { } end ? $" · Expiration {end.UtcDateTime:u}" : "";
            lines.Add($"{name} {build.AppBuildVersion ?? "—"} · {build.BuildProfile ?? "—"} · {build.StatusName} · {artifact}{until}");
        }
        if (group.Required("Android")) Platform("Android", group.Android);
        if (group.Required("iOS")) Platform("iOS", group.Ios);
        return string.Join(Environment.NewLine, lines);
    }
}

partial class MainWindow
{
    void ReleaseAssistant(ReleaseGroup group, ReleaseReview review, Button from)
    {
        var summary = ReleaseReport.Summary(group, review, DateTimeOffset.UtcNow);
        var editor = new TextBox
        {
            Text = ReleaseReport.StoreText(group, review), AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, MinHeight = 100, MaxHeight = 180, MaxLength = 4000
        };
        var feedback = Description("");
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var copy = ActionButton("Copy store notes", primary: true);
        var copyReport = ActionButton("Copy report");
        var export = ActionButton("Export report");
        string Report() => $"{summary}\n\nWhat's new\n{editor.Text?.Trim()}";
        copy.Click += async (_, _) => feedback.Text = string.IsNullOrWhiteSpace(editor.Text) ? "Enter release notes first." :
            await CopyText(editor.Text.Trim()) ? "Store notes copied." : "Clipboard unavailable.";
        copyReport.Click += async (_, _) => feedback.Text = await CopyText(Report()) ? "Report copied." : "Clipboard unavailable.";
        export.Click += async (_, _) =>
        {
            export.IsEnabled = false;
            try
            {
                var report = Report();
                var destination = await pickFile(new() { Title = "Export release report", DefaultExtension = "txt",
                    SuggestedFileName = "release-report.txt", ShowOverwritePrompt = true });
                if (destination == null) return;
                await File.WriteAllTextAsync(destination, report);
                feedback.Text = "Report saved.";
            }
            catch (Exception) { feedback.Text = "Cannot save report. Check the destination."; }
            finally { export.IsEnabled = true; }
        };
        var content = Stack(false, 12, LineUp("*,Auto", Label("Release assistant", 22, Ink, true), close),
            Description(summary), Label("What's new", 16, Ink, true),
            Description("Review before sharing. Edit this draft for the store. Only the report includes the summary. Private annotations and checklist details stay local."),
            editor, Description("Draft edits last until you close this window. Use Edit review to save reusable notes."),
            Stack(true, 8, copy, copyReport, export), feedback);
        ShowOverlay(new ScrollViewer { Content = content }, close, from, 680);
    }
}
