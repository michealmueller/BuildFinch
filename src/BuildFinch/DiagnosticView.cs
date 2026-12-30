using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace BuildFinch;

partial class MainWindow
{
    readonly Control sharingPanel;

    (Control Panel, Control Notice) DiagnosticSharing()
    {
        var notice = new Border { IsVisible = false };
        var sender = sessionLog.History.Sharing;
        if (sender == null)
            return (Description(PrivateSession.Enabled ? "Session only. Diagnostic sharing is disabled." :
                "Diagnostic sharing is unavailable in this build. Logs stay on this device."), notice);
        var share = new CheckBox { Content = "Share diagnostics with BuildFinch", IsChecked = sender.Enabled };
        if (sender.ShowNotice)
        {
            var stop = ActionButton("Turn off sharing");
            var dismiss = ActionButton("Dismiss notice");
            var text = Description("Diagnostic sharing is on by default. BuildFinch sends screen visits, feature activity and errors to Better Stack, which receives your IP address. Turn it off here or in Settings.");
            notice.Child = Box(LineUp("Auto,Auto,*", stop, dismiss, text), "#E6F0FF", new(18, 10));
            notice.IsVisible = true;
            void StartDelay()
            {
                if (!hideOnLogin && IsVisible && WindowState != WindowState.Minimized) sender.NoticeShown();
            }
            Opened += (_, _) => StartDelay();
            PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) StartDelay(); };
            stop.Click += (_, _) => share.IsChecked = false;
            dismiss.Click += (_, _) =>
            {
                sender.DismissNotice();
                notice.IsVisible = false;
            };
        }
        var test = ActionButton("Send test event");
        test.IsEnabled = sender.Enabled;
        var result = Description("");
        result.IsVisible = false;
        void Status(string text)
        {
            result.Text = text;
            result.IsVisible = true;
        }
        share.IsCheckedChanged += (_, _) =>
        {
            bool value = share.IsChecked == true;
            if (value == sender.Enabled) return;
            bool saved = sender.SetEnabled(value);
            test.IsEnabled = sender.Enabled;
            if (!saved)
            {
                share.IsChecked = false;
                Status("Sharing is off for this session. Could not save your choice. Check it again after restarting.");
                notice.Child = Box(Description(result.Text!), "#E6F0FF", new(18, 10));
                notice.IsVisible = true;
                return;
            }
            notice.IsVisible = false;
            Status(value ? "Sharing new events. Earlier logs stay on this device." : "Sharing stopped. Queued events discarded.");
        };
        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            bool accepted = await sender.TestAsync();
            if (!sender.Enabled) return;
            Status(accepted ? "Better Stack accepted the test event." : "Test event failed. Check your connection and retry.");
            test.IsEnabled = true;
        };
        return (Box(Stack(false, 6, share,
            Description("On by default. Share new screen visits, feature activity and errors with the maintainers via Better Stack. Events include time, severity, app version and OS family. The service receives your IP address. No project details, device IDs or raw logs. Uncheck to stop sharing and discard queued events."),
            test, result), "#F8FAFD", new(12), 8), notice);
    }

    void ShowDiagnosticLog(Button from)
    {
        var log = sessionLog.History;
        log.Record(DiagnosticCode.DiagnosticsOpened);
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var searchLog = new TextBox { Watermark = "Search messages, dates or versions", MaxLength = 100 };
        AutomationProperties.SetName(searchLog, "Search diagnostic logs");
        var severity = Filter(150, "All severities", "Info", "Warning", "Error");
        AutomationProperties.SetName(severity, "Log severity");
        var reload = ActionButton("Refresh logs");
        var copy = ActionButton("Copy logs");
        var export = ActionButton("Export logs", primary: true);
        var status = Description("");
        var countLabel = Label("", 13, Muted);
        var rows = new StackPanel { Spacing = 4 };
        var scroll = new ScrollViewer { Content = rows, MinHeight = 95 };
        var previous = ActionButton("Newer");
        var next = ActionButton("Older");
        var entryList = log.Snapshot();
        DiagnosticEntry[] matches = [];
        const int pageSize = 50;
        int page = 0;
        void Draw()
        {
            rows.Children.Clear();
            int start = page * pageSize;
            countLabel.Text = matches.Length == 0 ? "No matching events" :
                $"{start + 1}–{Math.Min(matches.Length, start + pageSize)} of {matches.Length} · UTC";
            foreach (var item in matches.Skip(start).Take(pageSize))
            {
                var message = item.Message;
                var color = message.Severity switch
                {
                    LogSeverity.Error => "#AC3041", LogSeverity.Warning => "#98362D", _ => Accent
                };
                var row = LineUp("132,68,*",
                    Label(item.Time.UtcDateTime.ToString("MMM dd  HH:mm:ss"), 13, Muted),
                    Label(message.Severity.ToString(), 13, color, true),
                    Description($"{message.Area} · {message.Text}   ({item.Version})"));
                rows.Children.Add(Box(row, "#F8FAFD", new(10, 7), 6));
            }
            previous.IsEnabled = page > 0;
            next.IsEnabled = start + pageSize < matches.Length;
            copy.IsEnabled = export.IsEnabled = matches.Length > 0;
            scroll.ScrollToHome();
        }
        void FilterLog()
        {
            var query = searchLog.Text?.Trim() ?? "";
            matches = entryList.Where(e => (severity.SelectedIndex <= 0 ||
                e.Message.Severity.ToString() == severity.SelectedItem?.ToString()) &&
                e.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            page = 0;
            status.Text = log.StorageWarning ? "Some logs were unavailable. Recent events are kept in memory." : "";
            Draw();
        }
        searchLog.TextChanged += (_, _) => FilterLog();
        severity.SelectionChanged += (_, _) => FilterLog();
        previous.Click += (_, _) => { page--; Draw(); };
        next.Click += (_, _) => { page++; Draw(); };
        async Task Refresh()
        {
            reload.IsEnabled = false;
            await Task.Run(log.ReadInstallerResults);
            if (lifetime.IsCancellationRequested) return;
            entryList = log.Snapshot();
            FilterLog();
            reload.IsEnabled = true;
        }
        reload.Click += async (_, _) => await Refresh();
        string ReportText() => "BuildFinch diagnostic events · UTC" + Environment.NewLine +
            string.Join(Environment.NewLine, matches.Select(entry => entry.ToString()));
        copy.Click += async (_, _) =>
        {
            try
            {
                if (Clipboard == null) throw new InvalidOperationException();
                await Clipboard.SetTextAsync(ReportText());
                status.Text = "Matching events copied.";
            }
            catch { status.Text = "Cannot access clipboard."; }
        };
        export.Click += async (_, _) =>
        {
            try
            {
                var text = ReportText();
                var destination = await pickFile(new FilePickerSaveOptions { Title = "Export diagnostic logs",
                    SuggestedFileName = "BuildFinch-diagnostics.txt", DefaultExtension = "txt", ShowOverwritePrompt = true });
                if (destination == null) return;
                await File.WriteAllTextAsync(destination, text);
                status.Text = "Matching events exported.";
            }
            catch { status.Text = "Could not export logs. Check the destination and permissions."; }
        };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { copy, export } };
        var privacy = log.Folder == null ? "Session only. Events stay in memory unless you copy or export them." :
            "Up to 4,096 recent events over seven UTC dates. Copy and export include all matches. Clear logs in Privacy Center.";
        if (OperatingSystem.IsWindows() && log.Folder != null && !AppPreferences.StoreBuild)
        {
            privacy += " Private installer traces can include local paths. They are excluded from copies and exports.";
            var folder = ActionButton("Open log folder");
            folder.Click += async (_, _) =>
            {
                try { if (await Launcher.LaunchDirectoryInfoAsync(new(log.Folder))) return; }
                catch { }
                status.Text = "Could not open the log folder.";
            };
            actions.Children.Add(folder);
        }
        var header = Stack(false, 10, LineUp("*,Auto", Label("Logs & Diagnostics", 22, Ink, true), close),
            Description(privacy), LineUp("*,Auto,Auto", searchLog, severity, reload));
        var footer = Stack(false, 8, LineUp("*,Auto,Auto", countLabel, previous, next), actions, status);
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10,
            Children = { header, scroll, footer } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        FilterLog();
        ShowOverlay(layout, close, from, 840);
        if (OperatingSystem.IsWindows() && log.Folder != null) _ = Refresh();
    }
}
