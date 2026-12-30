using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    Control ExpoButton(Build build, bool primary = false)
    {
        var button = ActionButton("Open in Expo", primary: primary);
        var error = new TextBlock { Foreground = Color("#AC3041"), FontSize = 12,
            TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var url = build.ExpoPage;
        button.IsEnabled = url != null;
        button.Click += async (_, _) =>
        {
            if (url == null) return;
            button.IsEnabled = false;
            error.IsVisible = false;
            try
            {
                if (await openUri(url)) return;
            }
            catch (Exception) { }
            finally { button.IsEnabled = true; }
            error.Text = "Could not open the browser. Try Copy link in Builds.";
            error.IsVisible = true;
        };
        return Stack(false, 6, button, error);
    }

    sealed record BuildChoice(Build Build)
    {
        public override string ToString() =>
            $"{Build.PlatformName}  {Build.AppVersion ?? "—"} ({Build.AppBuildVersion ?? "—"}) · {Build.BuildProfile ?? "—"} · {Build.Id[..Math.Min(6, Build.Id.Length)]}";
    }

    void ShowComparison(Button from, Build? selected = null, Build? previous = null)
    {
        // Use a snapshot so a refresh cannot change either selector under the user.
        var options = builds.Concat(older).Prepend(previous).Prepend(selected).OfType<Build>().DistinctBy(b => b.Id)
            .Select(b => new BuildChoice(b)).ToArray();
        if (options.Length < 2) return;
        ComboBox Selector(int index, string title)
        {
            var combo = new ComboBox { ItemsSource = options, SelectedIndex = index,
                HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 300 };
            Avalonia.Automation.AutomationProperties.SetName(combo, title);
            return combo;
        }
        var first = Selector(0, "First build");
        var second = Selector(1, "Second build");
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var differences = new CheckBox { Content = "Differences only" };
        var table = new StackPanel { Spacing = 4 };
        var viewer = new ScrollViewer { Content = table };
        var summary = Label("", 13, Muted);
        const string columns = "132,*,*";
        void Draw()
        {
            if (first.SelectedItem is not BuildChoice a || second.SelectedItem is not BuildChoice b) return;
            table.Children.Clear();
            viewer.Offset = default;
            if (a.Build.Id == b.Build.Id)
            {
                summary.Text = "Choose two different builds.";
                return;
            }
            int changed = 0;
            static SelectableTextBlock Value(string? value) => new()
            {
                Text = string.IsNullOrWhiteSpace(value) ? "—" : value, FontSize = 13,
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Ink)
            };
            void Row(string label, Func<Build, string?> field)
            {
                string? x = field(a.Build), y = field(b.Build);
                var different = x != y;
                if (different) changed++;
                if (!different && differences.IsChecked == true) return;
                table.Children.Add(Box(LineUp(columns, Label(label, 13, different ? Accent : Muted, true),
                    Value(x), Value(y)), different ? "#EFF4FC" : "#F8FAFD", new(10, 9), 6));
            }
            Row("Platform", v => v.PlatformName);
            Row("Version", v => v.AppVersion);
            Row("Build number", v => v.AppBuildVersion);
            Row("Environment", v => v.EnvironmentName);
            Row("Profile", v => v.BuildProfile);
            Row("Channel", v => v.Channel);
            Row("Distribution", v => v.Distribution);
            Row("Status", v => v.StatusName);
            Row("Archive", v => v.IsExpired ? "Expired" : v.FileType?.ToUpperInvariant());
            Row("Installable", v => v.Installable ? "Yes, on eligible devices" : "No");
            Row("Created", v => v.CreatedAt.LocalDateTime.ToString("G"));
            Row("Duration", v => (v.CompletedAt - v.CreatedAt)?.ToString("c"));
            Row("Started by", v => v.InitiatedBy);
            Row("Commit", v => v.GitCommitHash);
            Row("Message", v => v.GitCommitMessage);
            Row("Build ID", v => v.Id);
            summary.Text = $"{changed} differing field{(changed == 1 ? "" : "s")}   ·   {options.Length} loaded builds";
            table.Children.Add(LineUp(columns, new Border(), ExpoButton(a.Build), ExpoButton(b.Build)));
        }
        first.SelectionChanged += (_, _) => Draw();
        second.SelectionChanged += (_, _) => Draw();
        differences.IsCheckedChanged += (_, _) => Draw();
        Draw();
        var top = Stack(false, 14,
            LineUp("*,Auto,Auto", Label("Compare builds", 23, Ink, true), differences, close),
            LineUp(columns, Label("Builds", 14, Muted, true), first, second), summary);
        top.Margin = new(0, 0, 0, 12);
        DockPanel.SetDock(top, Dock.Top);
        ShowOverlay(new DockPanel { Children = { top, viewer } }, close, from, 930);
    }
}
