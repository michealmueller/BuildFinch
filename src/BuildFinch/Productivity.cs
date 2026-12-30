using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace BuildFinch;

record FilterPreset(string Name, string Platform, string Format, string Status, string Environment,
    string Search, bool Favorites);

partial class MainWindow
{
    LocalFile<FilterPreset[]> filtersFile;
    readonly ILoginStartup login;
    bool hideOnLogin;

    internal void PrepareLogin()
    {
        hideOnLogin = configuration.Value.StartHidden;
        if (!hideOnLogin) return;
        ShowActivated = false;
        WindowState = WindowState.Minimized;
    }

    void FinishStartup()
    {
        if (!hideOnLogin || lifetime.IsCancellationRequested) return;
        hideOnLogin = false;
        if (configuration.Value.ShowHome) navigate(Section.Home);
        SendToTray();
    }

    void ShowStartupOptions(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var launch = new CheckBox { Content = "Launch BuildFinch at login" };
        var hidden = new CheckBox { Content = "Start in the tray at login", IsChecked = configuration.Value.StartHidden };
        var cacheBuilds = new CheckBox { Content = "Keep recent builds for offline browsing",
            IsChecked = configuration.Value.CacheBuilds, IsEnabled = !sessionOnly };
        var status = new TextBlock { Foreground = Color(Accent), TextWrapping = TextWrapping.Wrap };
        try
        {
            if (PrivateSession.Enabled) launch.IsEnabled = false;
            else launch.IsChecked = login.Enabled;
        }
        catch (Exception) { launch.IsEnabled = false; status.Text = "Login preferences are unavailable."; }
        hidden.IsEnabled = launch.IsEnabled && launch.IsChecked == true;
        var changing = false;
        launch.IsCheckedChanged += (_, _) =>
        {
            if (changing) return;
            try
            {
                login.Set(launch.IsChecked == true);
                hidden.IsEnabled = launch.IsChecked == true;
                status.Text = "Login preference updated.";
            }
            catch (Exception)
            {
                changing = true;
                launch.IsChecked = launch.IsChecked != true;
                changing = false;
                status.Text = "Could not change login startup. Check permissions and use a published application.";
            }
        };
        hidden.IsCheckedChanged += (_, _) =>
        {
            configuration.Save(configuration.Value with { StartHidden = hidden.IsChecked == true });
            status.Text = configuration.Warning ?? "Startup behavior updated.";
        };
        cacheBuilds.IsCheckedChanged += (_, _) =>
        {
            var enabled = cacheBuilds.IsChecked == true;
            configuration.Save(configuration.Value with { CacheBuilds = enabled });
            if (enabled) SaveCatalog();
            else projects.ClearCatalogs();
            status.Text = configuration.Warning ?? cache.Warning ?? (enabled ? "Offline browsing enabled." : "Saved catalog removed.");
        };
        TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap,
            Foreground = Color(Muted), FontSize = 13, LineHeight = 19 };
        ShowOverlay(Stack(false, 12, LineUp("*,Auto", Label("Startup & offline", 22, Ink, true), close),
            launch, hidden, Hint("Applies to this copy on your next sign-in. Linux keeps the minimized window on the taskbar. Token setup stays visible."),
            cacheBuilds, Hint(sessionOnly ? "Offline browsing requires a saved Expo token." :
            "Save up to 100 recent builds on this device. When Expo is unreachable you can browse saved builds and refresh to reconnect. Turning this off clears the catalog."),
            status), close, from, 560);
    }

    static string ModKey => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl";

    void Shortcut(object? sender, KeyEventArgs e)
    {
        if (!closing && !quitting && HandleZoom(e)) { e.Handled = true; return; }
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None && !closing && !quitting)
        {
            e.Handled = true;
            _ = OpenGuide();
            return;
        }
        if (closePrompt.IsVisible)
        {
            if (e.Key == Key.Escape) { e.Handled = true; DismissClosePrompt(); }
            return;
        }
        if (overlay.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (restoreDetails != null) restoreDetails();
                else HideDetails();
            }
            return;
        }
        if (!sidebar.IsEnabled || closing || quitting) return;
        if (drawer && e.Key == Key.Escape) { CloseDrawer(); e.Handled = true; return; }
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (inExpo && e.KeyModifiers == KeyModifiers.None && e.Key == Key.F5)
        {
            e.Handled = true;
            _ = Load(false);
            return;
        }
        if (e.Key == Key.D0 && e.KeyModifiers == (modifier | KeyModifiers.Shift))
        {
            navigate(Section.Home);
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers != modifier) return;
        switch (e.Key)
        {
            case Key.F when showingDownloads: historySearch.Focus(); historySearch.SelectAll(); break;
            case Key.F when inExpo: FocusBuildSearch(); break;
            case Key.K: ShowCommands(); break;
            case Key.B: ToggleSidebar(); break;
            case Key.R when inExpo: _ = Load(false); break;
            case Key.D when inExpo: navigate(Section.Downloads); break;
            case Key.OemComma: navigate(Section.Settings); break;
            default:
                var target = Destinations.FirstOrDefault(d => d.Key == e.Key && (inExpo || !ExpoPage(d.Page)));
                if (target == null) return;
                navigate(target.Page);
                break;
        }
        e.Handled = true;
    }

    void ShowFilters(Button from)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var name = new TextBox { Watermark = "Name this filter", MaxLength = 48 };
        var save = ActionButton("Save current", primary: true);
        var reset = ActionButton("Reset filters");
        var list = new StackPanel { Spacing = 8 };
        var feedback = Label("", 13, Muted);
        bool Valid(FilterPreset p) => p is { Name.Length: > 0 and <= 48, Search.Length: <= 128 } &&
            platform.Items.Contains(p.Platform) && format.Items.Contains(p.Format) &&
            status.Items.Contains(p.Status) && environment.Items.Contains(p.Environment);
        var presets = (filtersFile.Read() ?? []).Where(Valid).ToList();
        void Apply(FilterPreset? preset)
        {
            if (busy) { feedback.Text = "Wait for the refresh to finish."; return; }
            platform.SelectedItem = preset?.Platform ?? platform.Items[0];
            format.SelectedItem = preset?.Format ?? format.Items[0];
            status.SelectedItem = preset?.Status ?? status.Items[0];
            environment.SelectedItem = preset?.Environment ?? environment.Items[0];
            search.Text = preset?.Search ?? "";
            onlyFavorites.IsChecked = preset?.Favorites == true;
            Render();
            HideDetails();
        }
        reset.Click += (_, _) => Apply(null);
        void Draw()
        {
            list.Children.Clear();
            feedback.Text = filtersFile.Warning ?? (presets.Count == 0 ? "No saved filters yet." :
                "Save with an existing name to update that filter.");
            foreach (var p in presets)
            {
                var apply = ActionButton("Apply");
                apply.Click += (_, _) => Apply(p);
                var delete = ActionButton("Delete");
                delete.Click += (_, _) =>
                {
                    if (filtersFile.Save(presets.Except([p]).ToArray())) presets.Remove(p);
                    Draw();
                };
                string summary = string.Join(" · ", new[] { p.Platform, p.Format, p.Environment, p.Status,
                    p.Search, p.Favorites ? "Favorites" : "" }.Where(s => s.Length > 0));
                var details = Label(summary, 12, Muted);
                ToolTip.SetTip(details, summary);
                list.Children.Add(Box(LineUp("*,Auto,Auto", Stack(false, 5, Label(p.Name, 15, Ink, true),
                    details), apply, delete), "#F4F7FB", new(14), 8));
            }
        }
        save.Click += (_, _) =>
        {
            var key = name.Text?.Trim();
            if (string.IsNullOrEmpty(key)) { feedback.Text = "Enter a filter name."; return; }
            var preset = new FilterPreset(key, (string)platform.SelectedItem!, (string)format.SelectedItem!,
                (string)status.SelectedItem!, (string)environment.SelectedItem!, search.Text ?? "", onlyFavorites.IsChecked == true);
            var next = presets.Where(p => !string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)).Prepend(preset).ToList();
            if (filtersFile.Save(next.ToArray())) { presets = next; name.Clear(); }
            Draw();
        };
        Draw();
        var top = Stack(false, 14, LineUp("*,Auto,Auto", Label("Saved filters", 22, Ink, true), reset, close),
            LineUp("*,Auto", name, save), feedback);
        top.Margin = new(0, 0, 0, 12);
        DockPanel.SetDock(top, Dock.Top);
        ShowOverlay(new DockPanel { Children = { top, new ScrollViewer { Content = list } } }, close, from, 680);
    }
}
