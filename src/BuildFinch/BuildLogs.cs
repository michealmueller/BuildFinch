using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;

namespace BuildFinch;

record LogLine(string Text, bool Error)
{
    public string? Phase { get; init; }

    // Display known stage labels only. Raw log metadata may contain private values.
    static string? Stage(string? phase) => phase switch
    {
        "PREPARE_PROJECT" or "SPIN_UP_BUILDER" => "Setup",
        "INSTALL_DEPENDENCIES" => "Install",
        "PREBUILD" or "RUN_EXPO_PREBUILD" => "Prebuild",
        "RUN_GRADLEW" => "Gradle",
        "RUN_FASTLANE" => "Fastlane",
        "UPLOAD_ARTIFACTS" or "UPLOAD_APPLICATION_ARCHIVE" => "Upload",
        _ => null
    };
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
        string? phase = null;
        if (raw.TrimStart().StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;
                if (root.TryGetProperty("phase", out var stage) && stage.ValueKind == JsonValueKind.String)
                    phase = Stage(stage.GetString());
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
        return new(Sensitive.IsMatch(text) ? "[Sensitive line hidden]" : text, error) { Phase = phase };
    }
}

record BuildLog(LogLine[] Lines, bool Partial)
{
    public static Task Export(string destination, LogLine[] selection) =>
        File.WriteAllLinesAsync(destination, selection.Select(l => l.Text));

    public LogLine[] Find(string? query, bool errors, string? phase = null) => Lines.Where(l =>
        (phase == null || l.Phase == phase) && (!errors || l.Error) &&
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
        var header = Stack(false, 9, LineUp("*,Auto", Label("Build logs", 21, Ink, true), close));
        ShowOverlay(new ScrollViewer { Content = header }, close, from, 850);
        await PopulateLog(expo, build, header, cancel, false);
    }

    async Task PopulateLog(IBuildLogSource expo, Build build, StackPanel header, CancellationTokenSource cancel, bool inline)
    {
        var scope = path;
        bool Active() => !cancel.IsCancellationRequested && scope == path && !ProjectDenied;
        var query = new TextBox { Watermark = "Search log", MaxLength = 150 };
        Avalonia.Automation.AutomationProperties.SetName(query, "Search build log");
        var errors = new CheckBox { Content = "Errors only" };
        var save = ActionButton("Export matches");
        save.IsEnabled = false;
        var info = Description("Loading build logs…");
        var rows = Stack(false, 4);
        rows.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        var viewer = new ScrollViewer { Content = rows, Height = inline ? 220 : 265 };
        header.Children.Add(LineUp("*,Auto,Auto", query, errors, save));
        header.Children.Add(info);
        header.Children.Add(viewer);
        header.Children.Add(Description("Common secrets and URLs are hidden. Review the exported text before sharing it."));
        BuildLog log;
        try { log = await expo.Logs(path, build.Id, cancel.Token); }
        catch (Exception)
        {
            if (Active()) sessionLog.History.Record(DiagnosticCode.LogsFailed);
            info.Text = "Logs unavailable. Check access or open the build in Expo.";
            return;
        }
        if (!Active()) return;
        sessionLog.History.Record(DiagnosticCode.LogsLoaded);
        cancel.CancelAfter(Timeout.InfiniteTimeSpan);
        if (log.Partial && build.ExpoPage != null) header.Children.Insert(1, ExpoButton(build));
        if (build.Status == "ERRORED")
        {
            var hint = await Task.Run(() => BuildDiagnosis.Explain(build, log.Lines));
            if (!Active()) return;
            var advice = Description($"Suggested check · {hint.Area}\n{hint.Advice}");
            header.Children.Insert(1, inline ? Box(advice, "#FFECEF", new(12), 8) : advice);
        }
        LogLine[] matches = [];
        var stages = new ListBox { Width = 116, MaxHeight = viewer.Height, Background = Color("#F8FAFD") };
        if (inline)
        {
            var names = log.Lines.Select(l => l.Phase).OfType<string>().Distinct().ToArray();
            if (names.Length > 0)
            {
                Avalonia.Automation.AutomationProperties.SetName(stages, "Filter log by stage");
                stages.ItemsSource = new[] { "All stages" }.Concat(names).ToArray();
                stages.SelectedIndex = 0;
                var position = header.Children.IndexOf(viewer);
                header.Children.Remove(viewer);
                header.Children.Insert(position, LineUp("Auto,*", stages, viewer));
                stages.SelectionChanged += (_, _) => Draw();
            }
            if (log.Lines.FirstOrDefault(l => l.Error && l.Text != "[Sensitive line hidden]") is { } first)
            {
                var copy = ActionButton("Copy error");
                copy.Click += async (_, _) =>
                {
                    if (Active()) info.Text = await CopyText(first.Text) ? "First error copied." : "Cannot access clipboard.";
                };
                header.Children.Insert(header.Children.Count - 1, LineUp("*,Auto", Description(first.Text), copy));
            }
        }
        void Draw()
        {
            matches = log.Find(query.Text, errors.IsChecked == true, stages.SelectedIndex > 0 ? stages.SelectedItem as string : null);
            rows.Children.Clear();
            viewer.Offset = default;
            info.Text = (log.Partial ? "Partial log · Some lines may be missing. Check Expo for the full log. " : "") + (log.Lines.Length == 0 ?
                "No logs available. Check the Expo build page." :
                $"{matches.Length} {(matches.Length == 1 ? "match" : "matches")} · Showing the last {Math.Min(150, matches.Length)}");
            foreach (var line in matches.TakeLast(150))
            {
                var text = Description(line.Text);
                text.Foreground = Color(line.Error ? "#AC3041" : Ink);
                if (inline) text.FontFamily = LogFont;
                rows.Children.Add(inline && line.Error ? Box(text, "#FFECEF", new(4), 3) : text);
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
                if (destination == null || !Active()) return;
                await BuildLog.Export(destination, selection);
                info.Text = $"Saved {selection.Length} lines.";
            }
            catch (Exception) { sessionLog.History.Record(DiagnosticCode.ExportFailed); info.Text = "Could not save the log."; }
        };
        Draw();
    }

    static readonly Avalonia.Media.FontFamily LogFont = new("Cascadia Mono, Menlo, Consolas, monospace");
}
