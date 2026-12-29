using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;

namespace BuildFinch;

record LogLine(string Text, bool Error)
{
    static readonly Regex Sensitive = new(
        @"https?://|authorization|bearer\s|token|secret|password|passwd|private.key|api.?key|cookie|[A-Za-z0-9_+/=-]{40}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly Regex Escape = new(@"\x1b\[[0-9;]*[a-zA-Z]", RegexOptions.NonBacktracking);

    static readonly Regex SuccessCounts = new(
        @"\b(?:(?:0|no)\s+(?:errors?|exceptions?|failures?|(?:tests?|tasks?)\s+failed)|0\s+failed)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static LogLine Parse(string raw)
    {
        var text = raw;
        var error = false;
        if (raw.TrimStart().StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;
                if (root.TryGetProperty("level", out var level))
                    error = level.ToString().ToLowerInvariant() is "error" or "fatal" or "50" or "60";
                if ((root.TryGetProperty("msg", out var message) || root.TryGetProperty("message", out message))
                    && message.ValueKind == JsonValueKind.String) text = message.GetString()!;
            }
            catch (JsonException) { }
        }
        text = Escape.Replace(text, "").ReplaceLineEndings(" ");
        var evidence = SuccessCounts.Replace(text, "");
        error |= evidence.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            evidence.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
            evidence.Contains("exception", StringComparison.OrdinalIgnoreCase) ||
            evidence.Contains("fatal", StringComparison.OrdinalIgnoreCase) ||
            evidence.Contains("out of memory", StringComparison.OrdinalIgnoreCase);
        return new(Sensitive.IsMatch(text) ? "[Sensitive line hidden]" : text, error);
    }
}

record BuildLog(LogLine[] Lines, bool Partial)
{
    public static Task Export(string destination, LogLine[] selection) =>
        File.WriteAllLinesAsync(destination, selection.Select(l => l.Text));

    public LogLine[] Find(string? query, bool errors) => Lines.Where(l => (!errors || l.Error) &&
        l.Text.Contains(query?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
}

partial class MainWindow
{
    CancellationTokenSource? logRequest;

    async Task ShowBuildLog(ExpoClient expo, Build build, Button from)
    {
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        logRequest = cancel;
        cancel.CancelAfter(TimeSpan.FromSeconds(45));
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var query = new TextBox { Watermark = "Search log", MaxLength = 150 };
        Avalonia.Automation.AutomationProperties.SetName(query, "Search build log");
        var errors = new CheckBox { Content = "Errors only" };
        var save = ActionButton("Export matches");
        save.IsEnabled = false;
        var info = Description("Loading build logs…");
        var rows = Stack(false, 4);
        var viewer = new ScrollViewer { Content = rows, Height = 265 };
        var header = Stack(false, 9, LineUp("*,Auto", Label("Build logs", 21, Ink, true), close),
            LineUp("*,Auto,Auto", query, errors, save), info, viewer,
            Description("Common secrets and URLs are hidden. Review the exported text before sharing it."));
        ShowOverlay(new ScrollViewer { Content = header }, close, from, 850);
        BuildLog log;
        try { log = await expo.Logs(path, build.Id, cancel.Token); }
        catch (Exception)
        {
            info.Text = "Logs unavailable. Check access or open the build in Expo.";
            return;
        }
        if (logRequest != cancel || cancel.IsCancellationRequested || ProjectDenied) return;
        cancel.CancelAfter(Timeout.InfiniteTimeSpan);
        if (log.Partial && build.ExpoPage != null) header.Children.Insert(1, ExpoButton(build));
        if (build.Status == "ERRORED")
        {
            var hint = await Task.Run(() => BuildDiagnosis.Explain(build, log.Lines));
            if (logRequest != cancel || ProjectDenied) return;
            header.Children.Insert(1, Description($"Suggested check · {hint.Area}\n{hint.Advice}"));
        }
        LogLine[] matches = [];
        void Draw()
        {
            matches = log.Find(query.Text, errors.IsChecked == true);
            rows.Children.Clear();
            viewer.Offset = default;
            info.Text = (log.Partial ? "Partial log · Some lines may be missing. Check Expo for the full log. " : "") + (log.Lines.Length == 0 ?
                "No logs available. Check the Expo build page." :
                $"{matches.Length} matches · Showing the last {Math.Min(150, matches.Length)}");
            foreach (var line in matches.TakeLast(150))
            {
                var text = Description(line.Text);
                text.Foreground = Color(line.Error ? "#AC3041" : Ink);
                rows.Children.Add(text);
            }
            save.IsEnabled = matches.Length > 0;
        }
        query.TextChanged += (_, _) => Draw();
        errors.IsCheckedChanged += (_, _) => Draw();
        save.Click += async (_, _) =>
        {
            var selection = matches;
            try
            {
                var destination = await pickFile(new() { Title = "Export matches", DefaultExtension = "txt",
                    SuggestedFileName = "build-log.txt", ShowOverwritePrompt = true });
                if (destination == null || logRequest != cancel || ProjectDenied) return;
                await BuildLog.Export(destination, selection);
                info.Text = $"Saved {selection.Length} lines.";
            }
            catch (Exception) { info.Text = "Could not save the log."; }
        };
        Draw();
    }
}
