using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace QuantumOps;

partial class MainWindow
{
    readonly DomainWatches watches;
    readonly DispatcherTimer watchTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    Control WatchEditor(TextBox target, TextBox selector)
    {
        var rows = Stack(false, 10);
        int[] intervals = [1, 6, 24], days = [1, 7, 30];
        var every = Filter(130, "Hourly", "Every 6 hours", "Daily");
        var retention = Filter(120, "1 day", "7 days", "30 days");
        every.SelectedIndex = 2;
        retention.SelectedIndex = 1;
        var registry = new CheckBox { Content = "Include IANA directory and registry RDAP checks" };
        var alerts = new CheckBox { Content = "Desktop change alerts and 30-day expiry reminders" };
        var save = ActionButton("Start monitoring");
        var feedback = Description("");
        save.Click += async (_, _) =>
        {
            var host = DomainInput.Host(target.Text ?? "");
            var key = selector.Text?.Trim() ?? "";
            if (host == null || System.Net.IPAddress.TryParse(host, out _) || !DomainInput.Selector(host, key))
            {
                feedback.Text = "Enter a domain and optional DKIM selector above.";
                return;
            }
            if (every.SelectedIndex == 2 && retention.SelectedIndex == 0)
            {
                feedback.Text = "Keep at least 7 days to compare daily checks.";
                return;
            }
            if (watches.Items.Any(w => w.Host == host))
            {
                feedback.Text = "Already monitoring this domain. Remove it before changing its settings.";
                return;
            }
            if (!watches.Put(new(host, key, intervals[every.SelectedIndex], days[retention.SelectedIndex],
                registry.IsChecked == true, alerts.IsChecked == true, false, [])))
            {
                feedback.Text = watches.Warning ?? "Could not save. Limit 16 domains.";
                return;
            }
            feedback.Text = "Saved locally. Checks continue while QuantumOps runs.";
            registry.IsChecked = alerts.IsChecked = false;
            await watches.Run(host);
        };
        void Draw()
        {
            rows.Children.Clear();
            save.IsEnabled = !watches.Busy;
            if (watches.Warning != null) rows.Children.Add(Description(watches.Warning));
            if (watches.Busy) rows.Children.Add(Description("Checking monitored domains…"));
            foreach (var w in watches.Items)
            {
                var pause = ActionButton(w.Paused ? "Resume" : "Pause");
                var check = ActionButton("Check now");
                var remove = ActionButton("Remove");
                var confirm = ActionButton("Delete history and stop");
                confirm.IsVisible = false;
                remove.Click += (_, _) => confirm.IsVisible = !confirm.IsVisible;
                confirm.Click += (_, _) => watches.Remove(w.Host);
                pause.Click += (_, _) => watches.Put(w with { Paused = !w.Paused });
                check.Click += async (_, _) => await watches.Run(w.Host);
                var buttons = Stack(true, 5, check, pause, remove);
                buttons.IsEnabled = confirm.IsEnabled = !watches.Busy;
                var body = Stack(false, 7, Label(w.Host, 16, Ink, true),
                    Description($"{(w.Paused ? "Paused" : $"Every {w.Hours}h")} · {w.Days} days · DKIM {(w.Selector == "" ? "off" : w.Selector)} · RDAP {(w.Registry ? "on" : "off")} · alerts {(w.Alerts ? "on" : "off")}"),
                    buttons, confirm);
                if (w.History.Length > 0)
                {
                    var sample = w.History[0];
                    body.Children.Add(Description($"Last check {sample.At.LocalDateTime:g} · {sample.Values.Count(v => v.Fingerprint == null)} unavailable"));
                    var dates = w.History.Select(s => s.At.LocalDateTime.ToString("G")).ToArray();
                    var recent = new ComboBox { ItemsSource = dates, SelectedIndex = 0 };
                    var older = new ComboBox { ItemsSource = dates, SelectedIndex = Math.Min(1, dates.Length - 1) };
                    var detail = Description("");
                    void Compare()
                    {
                        if (recent.SelectedIndex < 0 || older.SelectedIndex < 0) return;
                        var current = w.History[recent.SelectedIndex];
                        var changes = current.Changes([w.History[older.SelectedIndex]]);
                        detail.Text = (changes.Length == 0 ? "No differences among comparable checks." : string.Join("\n", changes)) +
                            "\n" + string.Join("\n", current.Values.Select(v => $"{v.Check} · {v.Status}")) +
                            (current.Certificate is { } tls ? $"\nTLS expiry {tls:u}" : "") +
                            (current.Registration is { } date ? $"\nRegistration expiry {date:u}" : "");
                    }
                    recent.SelectionChanged += (_, _) => Compare();
                    older.SelectionChanged += (_, _) => Compare();
                    Compare();
                    body.Children.Add(FindingsGroup("Compare saved checks", Stack(false, 7,
                        LineUp("*,*", Stack(false, 3, Label("From"), older), Stack(false, 3, Label("To"), recent)), detail), false));
                }
                rows.Children.Add(Box(body, "White", new(12), 8));
            }
        }
        rows.AttachedToVisualTree += (_, _) => { watches.Changed += Draw; Draw(); };
        rows.DetachedFromVisualTree += (_, _) => watches.Changed -= Draw;
        return FindingsGroup("Scheduled domain monitoring", Stack(false, 8,
            Description("Save the domain and selector above. Checks use device DNS and HTTPS while the app runs. Only statuses, dates and record fingerprints are saved. Optional RDAP sends the domain to its registry. Alerts can show domain names."),
            LineUp("*,*", Stack(false, 4, Label("Frequency"), every), Stack(false, 4, Label("Keep history"), retention)),
            registry, alerts, save, feedback, rows), false);
    }
}
