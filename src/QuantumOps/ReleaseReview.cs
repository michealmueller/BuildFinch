using Avalonia.Controls;
using Avalonia.Media;

namespace QuantumOps;

record ReviewStep(string Name, bool Done);
record ReleaseReview(string Version, string Environment, string? Android, string? Ios,
    ReviewStep[] Steps, string Status, string Notes, string PrivateNotes, bool Pinned = false, string Tags = "", string Target = "Both platforms",
    string AndroidTags = "", string IosTags = "")
{
    public static readonly string[] States = ["Untested", "Testing", "Passed", "Failed"];
    public bool Matches(ReleaseGroup group) => Version == group.Version && Environment == group.Environment;

    public static ReleaseReview For(ReleaseGroup group, ReleaseReview? prior)
    {
        var current = new ReleaseReview(group.Version, group.Environment, group.Android?.Id, group.Ios?.Id,
            [new("Install and launch", false), new("Verify core flows", false), new("Review permissions", false)],
            States[0], "", "", Target: group.Target);
        if (prior == null || !prior.Matches(group)) return current;
        if (current.Android == prior.Android && current.Ios == prior.Ios && current.Target == prior.Target &&
            (prior.Status != "Passed" || group.State == "Ready for review")) return prior;
        return current with
        {
            Steps = prior.Steps.Select(s => s with { Done = false }).ToArray(),
            Notes = prior.Notes, PrivateNotes = prior.PrivateNotes, Tags = prior.Tags, Pinned = prior.Pinned,
            AndroidTags = current.Android == prior.Android ? prior.AndroidTags : "",
            IosTags = current.Ios == prior.Ios ? prior.IosTags : ""
        };
    }
}

partial class MainWindow
{
    readonly Dictionary<string, ReleaseReview[]> temporaryReviews = [];

    LocalFile<ReleaseReview[]> ReviewFile() => new(api is ExpoClient ? projects.Folder(selected.Id) :
        configuration.Folder, "release-reviews.json");

    ReleaseReview[]? ReadReviews()
    {
        if (sessionOnly) return temporaryReviews.GetValueOrDefault(path, []);
        var file = ReviewFile();
        var data = file.Read() ?? [];
        return file.Warning == null && data.All(r => r is { Steps.Length: <= 40, Notes: not null, PrivateNotes: not null }
            && r.Steps.All(s => s is { Name.Length: > 0 }) && ReleaseReview.States.Contains(r.Status)) ? data : null;
    }

    void EditReview(ReleaseGroup group, Button from)
    {
        var projectPath = path;
        var data = ReadReviews();
        if (data == null) { Message("Cannot read release reviews. Check your local profile."); return; }
        var saved = data.FirstOrDefault(r => r.Matches(group));
        var review = ReleaseReview.For(group, saved);
        var list = new StackPanel { Spacing = 6 };
        var steps = new List<CheckBox>();
        var status = Filter(165, ReleaseReview.States);
        status.SelectedItem = review.Status;
        var feedback = Description(saved != null && saved != review ?
            "New build detected. Retest both platforms. Your notes are preserved." :
            "Local to this project. Save before closing. Never include credentials.");
        void Add(string name, bool done)
        {
            var item = new CheckBox { Content = name, IsChecked = done };
            var remove = ActionButton("Remove");
            var row = LineUp("*,Auto", item, remove);
            remove.Click += (_, _) => { steps.Remove(item); list.Children.Remove(row); };
            steps.Add(item);
            list.Children.Add(row);
        }
        foreach (var step in review.Steps) Add(step.Name, step.Done);
        var input = new TextBox { Watermark = "New QA check", MaxLength = 100 };
        var add = ActionButton("Add check");
        add.Click += (_, _) =>
        {
            if (input.Text?.Trim() is not { Length: > 0 } name || steps.Count >= 40 ||
                steps.Any(s => string.Equals((string?)s.Content, name, StringComparison.OrdinalIgnoreCase)))
            {
                feedback.Text = "Enter a unique check. Each release supports up to 40 checks.";
                return;
            }
            Add(name, false);
            input.Text = "";
        };
        static TextBox Editor(string value) => new()
        {
            Text = value, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 80, MaxHeight = 150, MaxLength = 4000
        };
        var pin = new CheckBox { Content = "Pin release", IsChecked = review.Pinned };
        var tags = new TextBox { Text = review.Tags, MaxLength = 150, Watermark = "Tags separated by commas" };
        var androidTags = new TextBox { Text = review.AndroidTags, Watermark = "Android build tags", MaxLength = 150, IsVisible = group.Android != null };
        var iosTags = new TextBox { Text = review.IosTags, Watermark = "iOS build tags", MaxLength = 150, IsVisible = group.Ios != null };
        var notes = Editor(review.Notes);
        var annotations = Editor(review.PrivateNotes);
        var close = ActionButton("Cancel");
        close.Click += (_, _) => HideDetails();
        var save = ActionButton("Save review", primary: true);
        save.Click += (_, _) =>
        {
            if (path != projectPath || ProjectDenied) { feedback.Text = "Reopen this project and try again."; return; }
            var updated = review with
            {
                Steps = steps.Select(s => new ReviewStep((string)s.Content!, s.IsChecked == true)).ToArray(),
                AndroidTags = androidTags.Text?.Trim() ?? "", IosTags = iosTags.Text?.Trim() ?? "",
                Pinned = pin.IsChecked == true, Tags = tags.Text?.Trim() ?? "",
                Status = (string)status.SelectedItem!, Notes = notes.Text ?? "", PrivateNotes = annotations.Text ?? ""
            };
            if (updated.Status == "Passed" && !ReleaseGroup.From(builds).Any(g => updated.Matches(g) &&
                g.Android?.Id == updated.Android && g.Ios?.Id == updated.Ios &&
                (g with { Target = updated.Target }).State == "Ready for review"))
            {
                feedback.Text = "Check the latest builds. Every target needs an available package.";
                return;
            }
            if (updated.Status == "Passed" && (updated.Steps.Length == 0 || updated.Steps.Any(s => !s.Done)))
            {
                feedback.Text = "Complete every check before marking testing as passed.";
                return;
            }
            ReleaseReview[] next = [updated, .. data.Where(r => !r.Matches(group))];
            if (sessionOnly) temporaryReviews[path] = next;
            else if (!ReviewFile().Save(next)) { feedback.Text = "Could not save. Check local storage."; return; }
            HideDetails();
            if (current == Section.Releases) DrawReleases();
        };
        var clear = ActionButton("Clear review");
        clear.Click += (_, _) =>
        {
            if (path != projectPath || ProjectDenied) return;
            if (clear.Content is not "Confirm clear") { clear.Content = "Confirm clear"; return; }
            var next = data.Where(r => !r.Matches(group)).ToArray();
            if (sessionOnly) temporaryReviews[path] = next;
            else if (!ReviewFile().Save(next.Length == 0 ? null : next)) { feedback.Text = "Cannot clear review."; return; }
            HideDetails();
            if (current == Section.Releases) DrawReleases();
        };
        var body = Stack(false, 10, Label($"Review {group.Version} · {group.Environment}", 21, Ink, true),
            LineUp("Auto,*", pin, tags), androidTags, iosTags, LineUp("*,Auto", Label("Testing status", 15, Ink, true), status), list,
            LineUp("*,Auto", input, add), Label("Release notes", 14, Ink, true), notes,
            Label("Private annotations", 14, Ink, true), annotations, feedback, Stack(true, 8, save, close, clear));
        ShowOverlay(new ScrollViewer { Content = body }, close, from, 650);
    }
}
