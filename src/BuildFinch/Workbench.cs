using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace BuildFinch;

partial class MainWindow
{
    bool UsingWorkbench => current == Section.Builds && configuration.Value.Workbench;
    readonly ListBox workList = new() { Name = "WorkbenchBuilds", Background = Color(Palette.Surface) };
    readonly Border inspector = new() { Padding = new(18), Background = Color(Palette.Surface), CornerRadius = new(10) };
    readonly TextBlock workProject = Label("", 14, NavText, true);
    CancellationTokenSource? inlineLog;
    TabControl? inspectorTabs;
    bool reloadInspector;
    string? inspectedId;
    (Build Build, string Path, bool Offline, bool Saved, bool Active, bool Starred, bool CanChange)? inspected;
    bool updatingList;

    Control SetupWorkbench(out Border header)
    {
        AutomationProperties.SetName(workList, "Select a build");
        workList.SelectionChanged += (_, _) =>
        {
            if (!updatingList && workList.SelectedItem is ListBoxItem { Tag: Build build })
                InspectBuild(build);
        };
        var commands = SideButton("Find a command");
        commands.Content = Box(LineUp("Auto,*,Auto", SideIcon(SearchIcon), Label("Find a command", 13, NavText),
            Label(ModKey + "+K", 12, Quiet)), "#253B56", new(12, 6), 7);
        commands.Click += (_, _) => ShowCommands();
        var brand = Stack(true, 0, FinchMark(29), Label("  Build", 18, "White", true), Label("Finch", 18, Mint, true));
        header = Box(LineUp("Auto,*,300", brand, workProject, commands), Palette.Header, new(16, 9), 9);
        var keys = Stack(true, 22, Label("↑ ↓   Select build", 12, Muted),
            Label($"{ModKey}+F   Search builds", 12, Muted), Label("F5   Refresh", 12, Muted),
            Label($"{ModKey}+,   Settings", 12, Muted));
        keys.Margin = new(6, 9, 0, 0);
        DockPanel.SetDock(keys, Dock.Bottom);
        header.Margin = new(0, 10, 0, 0);
        return new DockPanel { Children = { keys, LineUp("284,*",
            Box(workList, "White", new(4), 10), inspector) } };
    }

    void DrawWorkbench(List<Build> matches)
    {
        workProject.Text = project.Text;
        captionProject.Text = project.Text;
        updatingList = true;
        var focused = workList.IsKeyboardFocusWithin;
        workList.Items.Clear();
        foreach (var b in matches)
        {
            var tone = b.Status switch { "ERRORED" => "#AC3041", "FINISHED" => "#087253", _ => Muted };
            var title = $"{b.PlatformName}  #{b.AppBuildVersion ?? "—"}";
            var summary = Stack(false, 5,
                LineUp("*,Auto", Label(title, 15, Ink, true), Label(b.StatusName, 12, tone, true)),
                LineUp("*,Auto", Label($"{b.AppVersion}  ·  {b.BuildProfile}", 12, Muted),
                    Label(b.CreatedAt.ToLocalTime().ToString("MMM d HH:mm"), 11, Muted)));
            var tile = Box(summary, "Transparent", new(10, configuration.Value.CompactDensity ? 7 : 12));
            tile.BorderThickness = new(3, 0, 0, 0);
            var row = new ListBoxItem { Tag = b, Content = tile, Padding = new(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            row.PropertyChanged += (_, change) =>
            {
                if (change.Property != ListBoxItem.IsSelectedProperty) return;
                tile.Background = Color(row.IsSelected ? "#E1F7EE" : "Transparent");
                tile.BorderBrush = Color(row.IsSelected ? Mint : "Transparent");
            };
            AutomationProperties.SetName(row, $"{title}, {b.StatusName}, {b.BuildProfile}");
            workList.Items.Add(row);
        }
        var index = Math.Max(0, matches.FindIndex(b => b.Id == inspectedId));
        if (matches.Count > 0)
        {
            workList.SelectedIndex = index;
            if (focused) (workList.SelectedItem as Control)?.Focus();
        }
        updatingList = false;
        if (matches.Count == 0)
        {
            ClearInspector();
            inspector.Child = Description(builds.Count == 0 ? "No builds loaded" : "No matches. Try another filter.");
        }
        else InspectBuild(matches[index]);
    }

    void ClearInspector()
    {
        reloadInspector = false;
        inspected = null;
        inspectorTabs = null;
        inlineLog?.Cancel();
        inlineLog?.Dispose();
        inlineLog = null;
        inspector.Child = null;
    }

    void InspectBuild(Build b)
    {
        var state = (b, path, offline, downloads.Saved(path, b.Id), downloads.Active(path, b.Id),
            starred.Contains(b.Id), CanChangeBuild);
        if (!reloadInspector && inspected == state) return;
        if (inspected?.Build.Id != b.Id) sessionLog.History.Record(DiagnosticCode.DetailsOpened);
        var previousTab = inspected?.Build.Id == b.Id && inspected?.Path == path ? inspectorTabs?.SelectedIndex : null;
        ClearInspector();
        inspected = state;
        inspectedId = b.Id;
        var headline = Stack(false, 4,
            Label($"{b.PlatformName}  #{b.AppBuildVersion ?? "—"}", 23, Ink, true),
            Label($"{b.AppVersion}  ·  {b.BuildProfile}  ·  {b.StatusName}", 14,
                b.Status == "ERRORED" ? "#AC3041" : Muted));
        var favorite = FavoriteButton(b);
        var controls = Stack(true, 8, favorite);
        if (b.ExpoPage != null) controls.Children.Add(ExpoButton(b));
        if (api is ExpoClient expo) BuildAction(controls, expo, b, favorite);
        var title = LineUp("*,Auto", headline, controls);
        title.Margin = new(0, 0, 0, 12);
        DockPanel.SetDock(title, Dock.Top);

        var overview = Stack(false, 14, BuildFields(b));
        var artifacts = Stack(false, 10, Label(b.IsExpired ? "Expired" : b.FileType?.ToUpperInvariant() ?? "No archive",
            18, Ink, true), Description(b.InstallHint));
        artifacts.Children.Add(BuildActions(b, artifacts));
        var logs = Stack(false, 9);
        TabItem Tab(string name, StackPanel body)
        {
            body.VerticalAlignment = VerticalAlignment.Top;
            body.Margin = new(0, 12, 0, 0);
            var tab = new TabItem { Header = Label(name, 15, Ink, true), Content = new ScrollViewer { Content = body } };
            AutomationProperties.SetName(tab, name);
            return tab;
        }
        var tabs = new TabControl { Items = { Tab("Overview", overview), Tab("Logs", logs), Tab("Artifacts", artifacts) } };
        tabs.Resources["SystemAccentColor"] = Avalonia.Media.Color.Parse(Mint);
        inspectorTabs = tabs;
        tabs.SelectionChanged += (_, _) =>
        {
            if (tabs.SelectedIndex != 1 || logs.Children.Count > 0) return;
            if (api is not IBuildLogSource client || offline || ProjectDenied)
            {
                logs.Children.Add(Description("Connect to Expo to view build logs."));
                return;
            }
            inlineLog = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            inlineLog.CancelAfter(TimeSpan.FromSeconds(45));
            _ = PopulateLog(client, b, logs, inlineLog, true);
        };
        inspector.Child = new DockPanel { Children = { title, tabs } };
        tabs.SelectedIndex = previousTab ?? 0;
    }

}
