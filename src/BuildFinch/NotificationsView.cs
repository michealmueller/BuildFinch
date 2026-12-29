using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace BuildFinch;

partial class MainWindow
{
    readonly AlertPreferences preferences;
    ActivityFeed activity;
    readonly Action<ActivityItem> showPopup;
    readonly StackPanel events = new() { Spacing = 8 };
    readonly TextBlock settingsMessage = Label("", 12, "#AC3041");
    readonly Button clearEvents = ActionButton("Clear notifications");
    internal readonly DispatcherTimer RefreshTimer = new();
    Window? popupWindow;

    void ConfigureTimer()
    {
        if (!workspaceReady) return;
        expiryTimer.Start();
        if (trayRefresh != null) trayRefresh.IsEnabled = true;
        RefreshTimer.Stop();
        if (preferences.Value.Seconds > 0 && !lifetime.IsCancellationRequested)
        {
            RefreshTimer.Interval = TimeSpan.FromSeconds(preferences.Value.Seconds);
            RefreshTimer.Start();
        }
        UpdateConnection();
    }

    void ChangeSettings(AlertSettings next)
    {
        if (restoring) return;
        var restart = next.Seconds != preferences.Value.Seconds;
        preferences.Save(next);
        if (!next.Desktop) popupWindow?.Close();
        if (restart) ConfigureTimer();
        settingsMessage.Text = preferences.Warning ?? "";
    }

    Control SetupNotifications()
    {
        var page = new DockPanel { Margin = new(30, 20, 30, 20) };
        var preview = ActionButton("Test pop-up");
        preview.Click += (_, _) => TryPopup(new ActivityItem("Test notification",
            "BuildFinch is ready to show desktop alerts.", DateTimeOffset.Now));
        var rules = ActionButton("Custom rules", primary: true);
        var heading = LineUp("*,Auto,Auto,Auto", Label("Notifications", 29, Ink, true), rules, preview, clearEvents);
        heading.Margin = new(0, 0, 0, 18);
        DockPanel.SetDock(heading, Dock.Top);
        page.Children.Add(heading);
        clearEvents.Click += (_, _) => { activity.Clear(); DrawActivity(); UpdateNavigation(); };

        var options = new StackPanel { Spacing = 2 };
        options.Children.Add(Label("Automatic refresh", 17, Ink, true));
        var interval = Filter(200, "Off", "Every 30 seconds", "Every minute", "Every 2 minutes", "Every 5 minutes");
        interval.SelectedIndex = Array.IndexOf(AlertSettings.Intervals, preferences.Value.Seconds);
        interval.Margin = new(0, 8, 0, 8);
        interval.SelectionChanged += (_, _) =>
        {
            if (interval.SelectedIndex >= 0)
                ChangeSettings(preferences.Value with { Seconds = AlertSettings.Intervals[interval.SelectedIndex] });
        };
        options.Children.Add(interval);
        var toggles = new List<Action<AlertSettings>>();
        void Toggle(string label, Func<AlertSettings, bool> read, Func<AlertSettings, bool, AlertSettings> update)
        {
            var check = new CheckBox { Content = label, IsChecked = read(preferences.Value) };
            toggles.Add(value => check.IsChecked = read(value));
            check.IsCheckedChanged += (_, _) => ChangeSettings(update(preferences.Value, check.IsChecked == true));
            options.Children.Add(check);
        }
        Toggle("Show desktop pop-ups", s => s.Desktop, (v, on) => v with { Desktop = on });
        options.Children.Add(new TextBlock { Text = "While BuildFinch is open. Turn off pop-ups to keep alerts only here.",
            Foreground = Color(Muted), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 14) });
        var ruleStatus = new TextBlock { Foreground = Color(Accent), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Margin = new(0, 0, 0, 10) };
        options.Children.Add(ruleStatus);
        var standardStart = options.Children.Count;
        options.Children.Add(Label("Events", 16, Ink, true));
        Toggle("New builds", s => s.NewBuilds, (v, on) => v with { NewBuilds = on });
        Toggle("Build completed", s => s.Finished, (v, on) => v with { Finished = on });
        Toggle("Build failed", s => s.Failed, (v, on) => v with { Failed = on });
        Toggle("Download completed or failed", s => s.Downloads, (v, on) => v with { Downloads = on });
        Toggle("Favorites expiring within 48 hours", s => s.Expiring, (v, on) => v with { Expiring = on });
        var environments = Label("Environments", 16, Ink, true);
        environments.Margin = new(0, 12, 0, 0);
        options.Children.Add(environments);
        foreach (var name in AlertSettings.Environments)
            Toggle(name, s => s.Includes(name), (v, on) => v with
            {
                Muted = AlertSettings.Environments.Where(e => e == name ? !on : !v.Includes(e)).ToArray()
            });
        var standard = options.Children.Skip(standardStart).ToArray();
        void ApplyRuleMode()
        {
            foreach (var control in standard) control.IsEnabled = !preferences.Value.Custom;
            ruleStatus.IsVisible = preferences.Value.Custom;
            ruleStatus.Text = $"Custom rules active ({preferences.Value.Rules?.Length}). Only matching events appear. Remove all rules to resume the settings below.";
        }
        refreshAlerts = () =>
        {
            interval.SelectedIndex = Array.IndexOf(AlertSettings.Intervals, preferences.Value.Seconds);
            foreach (var refresh in toggles) refresh(preferences.Value);
            ApplyRuleMode();
            settingsMessage.Text = preferences.Warning ?? "";
        };
        rules.Click += (_, _) => ShowRules(rules, ApplyRuleMode);
        ApplyRuleMode();
        settingsMessage.TextWrapping = TextWrapping.Wrap;
        settingsMessage.Text = preferences.Warning ?? "";
        options.Children.Add(settingsMessage);
        var settingsCard = Box(options, "White", new(20), 10);
        settingsCard.VerticalAlignment = VerticalAlignment.Top;
        page.Children.Add(LineUp("*,340", new ScrollViewer { Content = events }, new ScrollViewer { Content = settingsCard }));
        return page;
    }

    void ShowRules(Button from, Action changed)
    {
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var kind = Filter(216, AlertRule.Events);
        var os = Filter(164, AlertRule.Platforms);
        var env = Filter(190, AlertRule.Environments);
        var add = ActionButton("Add rule", primary: true);
        var list = new StackPanel { Spacing = 8 };
        var feedback = new TextBlock { Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var top = Stack(false, 14, LineUp("*,Auto", Label("Custom notification rules", 22, Ink, true), close),
            new TextBlock { Text = "Receive an alert when any rule matches. Rules replace the event and environment checkboxes. Changes save immediately.",
                FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = Color(Muted) },
            Stack(true, 10, kind, os, env, add), feedback);
        top.Margin = new(0, 0, 0, 14);
        DockPanel.SetDock(top, Dock.Top);
        AlertRule[] Current() => preferences.Value.Rules ?? [];
        void Save(AlertRule[] next)
        {
            ChangeSettings(preferences.Value with { Rules = next });
            changed();
            Draw();
        }
        void Draw()
        {
            list.Children.Clear();
            feedback.Text = preferences.Warning ?? (Current().Length == 0
                ? "No rules. Standard notification settings apply."
                : "Active rules   ·   Overlapping matches produce one alert.");
            foreach (var rule in Current())
            {
                var remove = ActionButton("Remove");
                remove.Click += (_, _) => Save(Current().Where(x => x != rule).ToArray());
                list.Children.Add(Box(LineUp("1.2*,1*,1*,Auto", Label(rule.Event, 14, Ink, true),
                    Label(rule.Platform), Label(rule.Environment), remove), "#F4F7FB", new(12, 8), 7));
            }
        }
        add.Click += (_, _) =>
        {
            var rule = new AlertRule((string)kind.SelectedItem!, (string)os.SelectedItem!, (string)env.SelectedItem!);
            if (Current().Contains(rule)) feedback.Text = "This rule already exists.";
            else Save([.. Current(), rule]);
        };
        Draw();
        ShowOverlay(new DockPanel { Children = { top, new ScrollViewer { Content = list } } }, close, from, 810);
    }

    bool CanShowActivity(ActivityItem item) => workspaceReady && !ProjectDenied &&
        (item.Title is not ("Budget threshold reached" or "Budget forecast") || Allowed(Section.Costs));

    int VisibleUnread => activity.Items.Take(activity.Unread).Count(CanShowActivity);

    void DrawActivity()
    {
        events.Children.Clear();
        var items = activity.Items.Where(CanShowActivity).ToArray();
        clearEvents.IsEnabled = items.Length > 0;
        if (update.State == UpdateState.Ready)
        {
            var review = ActionButton("Review update", primary: true);
            review.Click += (_, _) => navigate(Section.Updates);
            events.Children.Add(Box(LineUp("*,Auto", Label($"BuildFinch {update.Version} is ready", 15, Ink, true),
                review), "White", new(16), 10));
        }
        events.Children.Add(Label("Recent activity   ·   Last 50 alerts", 17, Ink, true));
        if (activity.Warning != null) events.Children.Add(Label(activity.Warning, 13, "#AC3041"));
        if (items.Length == 0)
            events.Children.Add(EmptyCard("No notifications yet. New events will appear here."));
        foreach (var item in items)
        {
            var title = Label(item.Title, 15, item.Failure ? "#AC3041" : Accent, true);
            var when = Label(item.Time.LocalDateTime.ToString("g"), 12, Muted);
            var details = Label(item.Description, 14);
            var row = Stack(false, 7, LineUp("*,Auto", title, when), details);
            if (item.BuildId is { } id)
            {
                var open = ActionButton("View build");
                open.Click += async (_, _) =>
                {
                    open.IsEnabled = false;
                    try
                    {
                        var source = path;
                        var build = builds.Concat(older).FirstOrDefault(b => b.Id == id);
                        if (build == null && !offline) build = await api.Favorite(path, id, lifetime.Token);
                        if (lifetime.IsCancellationRequested || source != path || ProjectDenied || current != Section.Notifications || overlay.IsVisible) return;
                        if (build != null) ShowDetails(build, open);
                        else details.Text = offline ? "Build not cached. Refresh to reconnect." : "Build unavailable in Expo.";
                    }
                    catch (Exception) { details.Text = "Could not load this build. Try again."; }
                    finally { open.IsEnabled = true; }
                };
                row.Children.Add(open);
            }
            events.Children.Add(Box(row, "White", new(18), 10));
        }
    }

    void Publish(IReadOnlyList<ActivityItem> batch)
    {
        if (current == Section.Notifications && IsVisible && WindowState != WindowState.Minimized)
        {
            activity.MarkRead();
            DrawActivity();
        }
        UpdateNavigation();
        if (batch.Count == 0 || !preferences.Value.Desktop || closing || lifetime.IsCancellationRequested) return;
        var item = batch.Count == 1 ? batch[0] : new ActivityItem($"{batch.Count} build updates",
            "Open Notifications to see all changes.", DateTimeOffset.Now, batch.Any(a => a.Failure));
        TryPopup(item);
    }

    void TryPopup(ActivityItem item)
    {
        try { showPopup(item); }
        catch (Exception) { settingsMessage.Text = "Desktop pop-ups unavailable. Events are still recorded here."; }
    }

    void ShowPopup(ActivityItem item)
    {
        popupWindow?.Close();
        var message = new TextBlock { Text = item.Description, TextWrapping = TextWrapping.Wrap,
            Foreground = Color("White"), FontSize = 13 };
        const int width = 385, padding = 16;
        message.Measure(new Size(width - 2 * padding, double.PositiveInfinity));
        var popup = new Window
        {
            Width = width, Height = Math.Clamp(Math.Ceiling(message.DesiredSize.Height) + 60, 104, 200),
            ShowActivated = false, Topmost = true, ShowInTaskbar = false,
            CanResize = false, SystemDecorations = SystemDecorations.None,
            Title = "BuildFinch", Background = Color(Palette.Header),
            Content = Box(Stack(false, 6, Label($"BuildFinch   ·   {item.Title}", 15,
                item.Failure ? "#FFB2B2" : Palette.Mint, true), message), Palette.Header, new(padding))
        };
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea;
            popup.Position = new PixelPoint(area.Right - (int)((popup.Width + 18) * screen.Scaling),
                area.Bottom - (int)((popup.Height + 18) * screen.Scaling));
        }
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timeout.Tick += (_, _) => popup.Close();
        popup.PointerPressed += (_, _) =>
        {
            popup.Close();
            if (item.Title == ReadyTitle && update.State == UpdateState.Ready)
                OpenSection(Section.Updates);
        };
        popup.Closed += (_, _) =>
        {
            timeout.Stop();
            if (popupWindow == popup) popupWindow = null;
        };
        popup.Show();
        popupWindow = popup;
        timeout.Start();
    }
}
