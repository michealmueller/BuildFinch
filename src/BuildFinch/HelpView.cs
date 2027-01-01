using Avalonia.Automation;
using Avalonia.Controls;

namespace BuildFinch;

partial class MainWindow
{
    const string ReleaseHighlights = "You can still receive an outage alert after unmuting. Downloads shows when you last checked a file and clears the old checksum result when you replace it.";
    const string FlatpakHighlights = "The Flatpak now starts reliably on desktops with a system tray. If the desktop Secret portal is unavailable, you can still connect to Expo for this session.";
    const string AppImageHighlights = "The Linux AppImage now includes a PNG icon and AppStream metadata. If you use the 3.10.11 AppImage, download this version manually once to use AppImageUpdate for future releases.";
    const string PackageInspectionHighlights = "Inspect and compare APK, AAB and IPA packages offline in Tools. Use File verification to check hashes and detached signatures. BuildFinch now signs SHA256SUMS.txt for manual downloads.";
    string? localGuide;

    async Task OpenGuide(TextBlock? status = null)
    {
        var page = current switch
        {
            Section.Home => localGuide,
            Section.Connect or Section.Dashboard => "Getting-Started",
            Section.Builds or Section.Favorites => "Expo-Build-Manager",
            Section.Analytics or Section.Costs => "Insights",
            Section.Notifications or Section.Settings => "Settings",
            Section.Downloads => "Downloads",
            Section.Updates => "Updates",
            _ => null
        };
        await OpenProjectPage(ProjectUrl + "/wiki" + (page == null ? "" : "/" + page), status);
    }

    const string ProjectUrl = "https://github.com/michealmueller/BuildFinch";

    async Task OpenProjectPage(string address, TextBlock? status)
    {
        if (status != null) status.IsVisible = false;
        try { if (await openUri(new Uri(address))) return; }
        catch (Exception) { /* Provide the public address if no browser is available. */ }
        sessionLog.History.Record(DiagnosticCode.BrowserFailed);
        if (status != null)
        {
            status.Text = $"Open this address in your browser: {address}";
            status.IsVisible = true;
        }
        else if (!closing && !quitting && !overlay.IsVisible && !closePrompt.IsVisible)
        {
            var close = ActionButton("Close");
            close.Click += (_, _) => HideDetails();
            ShowOverlay(Stack(false, 14, Label("Open the guide in a browser", 19, Ink, true),
                new SelectableTextBlock { Text = address, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Foreground = Color(Ink) }, close), close, paletteButton, 560);
        }
    }

    void ShowShortcuts(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var query = new TextBox { Watermark = "Search by action or key", MaxLength = 80 };
        AutomationProperties.SetName(query, "Search shortcuts");
        var rows = new StackPanel { Spacing = 8 };
        var scroll = new ScrollViewer { Content = rows, MaxHeight = Math.Min(360, Bounds.Height - 260) };
        (string Action, string Keys)[] items =
        [
            ("Open the current guide", "F1"),
            ("Quick search", $"{ModKey}+K"),
            ("Search tools, builds or downloads", $"{ModKey}+F"),
            ("Toggle sidebar", $"{ModKey}+B"),
            ("Refresh builds in Expo", $"{ModKey}+R or F5"),
            ("Downloads in Expo", $"{ModKey}+D"),
            ("Settings", $"{ModKey}+,"),
            ("Close a dialog or drawer", "Escape"),
            ("Zoom in or out", $"{ModKey}++ / {ModKey}+- or {ModKey}+wheel"),
            ("Reset zoom to 90%", $"{ModKey}+0"),
            .. Destinations.Select(d => (DestinationTitle(d) + (ExpoPage(d.Page) ? " in Expo" : ""), d.Shortcut))
        ];
        void Draw()
        {
            rows.Children.Clear();
            foreach (var (action, keys) in items)
                if ($"{action} {keys}".Contains(query.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase))
                    rows.Children.Add(LineUp("*,Auto", Label(action), Box(Label(keys, 13, Ink, true), "#EFF2F6", new(10, 5), 6)));
            if (rows.Children.Count == 0) rows.Children.Add(Description("No shortcuts found. Try a key like F1."));
            scroll.ScrollToHome();
        }
        query.TextChanged += (_, _) => Draw();
        Draw();
        ShowOverlay(Stack(false, 14, LineUp("*,Auto", Label("Keyboard shortcuts", 22, Ink, true), close),
            query, scroll), close, from, 550);
        query.Focus();
    }
}
