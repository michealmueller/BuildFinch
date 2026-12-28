using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace QuantumOps;

partial class MainWindow
{
    // The same fields configure the first request and later edits.
    sealed class ServiceFields
    {
        readonly TextBox group = new() { Watermark = "Ungrouped", MaxLength = 32 };
        readonly TextBox slow = new();
        readonly TextBox timeout = new();
        readonly TextBox failures = new();
        readonly ComboBox days = Filter(105, "7 days", "14 days", "30 days", "60 days");
        static readonly int[] Thresholds = [7, 14, 30, 60];
        public Control Form { get; }

        public ServiceFields(ServiceRules rules, bool compact)
        {
            Set(rules);
            AutomationProperties.SetName(days, compact ? "Certificate warning" : "New service · Certificate warning");
            Control Field(TextBox input, string caption)
            {
                AutomationProperties.SetName(input, compact ? caption : $"New service · {caption}");
                return Stack(false, 4, Label(caption, 13, Muted, true), input);
            }
            var fields = new[]
            {
                Field(group, "Service group"), Field(slow, "Slow at (ms)"),
                Field(timeout, "Timeout (seconds)"), Field(failures, "Failures before alert")
            };
            var expiry = Stack(false, 4, Label("TLS warning", 13, Muted, true), days);
            Form = compact ? Stack(false, 12, LineUp("*,*", fields[0], fields[1]), LineUp("*,*", fields[2], fields[3]), expiry)
                : LineUp("2*,*,*,1.3*,Auto", [.. fields, expiry]);
        }

        public void Set(ServiceRules rules)
        {
            group.Text = rules.Group;
            slow.Text = rules.SlowAfterMs.ToString();
            timeout.Text = rules.TimeoutSeconds.ToString();
            failures.Text = rules.AlertAfter.ToString();
            days.SelectedIndex = Array.IndexOf(Thresholds, rules.CertificateDays);
        }

        public ServiceRules Read()
        {
            // Zero is invalid for every numeric field and yields a field-specific message.
            static int Number(TextBox input) => int.TryParse(input.Text, out int value) ? value : 0;
            return new((group.Text ?? "").Trim(), Number(slow), Number(timeout), Number(failures),
                days.SelectedIndex < 0 ? 14 : Thresholds[days.SelectedIndex]);
        }
    }

    void ShowServiceRules(MonitoredService service, Button from)
    {
        var fields = new ServiceFields(service.Rules, compact: true);
        var warning = Description("");
        warning.Foreground = Color("#AC3041");
        warning.IsVisible = false;
        fields.Form.AddHandler(TextBox.TextChangingEvent, (_, _) => warning.IsVisible = false);
        var cancel = ActionButton("Cancel");
        var save = ActionButton("Save settings", primary: true);
        save.IsDefault = true;
        cancel.Click += (_, _) => HideDetails();
        save.Click += (_, _) =>
        {
            if (monitor.SetRules(service, fields.Read()) is { } error)
            {
                warning.Text = error;
                warning.IsVisible = true;
                return;
            }
            HideDetails();
        };
        var actions = Stack(true, 10, cancel, save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        ShowOverlay(Stack(false, 12, Label("Check settings", 22, Ink, true), Label(service.Name, 15, Accent, true),
            fields.Form, Description("Leave the group blank for Ungrouped. Desktop alerts must be on to receive notifications."),
            warning, actions), cancel, from, 530);
    }

    sealed class ServiceFilters
    {
        readonly ComboBox group = Filter(210, "All groups");
        readonly ComboBox status = Filter(148, "All statuses", "Healthy", "Slow", "Down", "Paused", "Pending");
        readonly TextBox search = new() { Watermark = "Search names or URLs", MaxLength = 512, CornerRadius = new(7) };
        readonly Button clear = ActionButton("Clear filters");
        string[] groups = ["All groups"];
        bool updating;
        public Control Bar { get; }

        public event Action? Changed;

        public ServiceFilters()
        {
            AutomationProperties.SetName(group, "Filter by group");
            AutomationProperties.SetName(status, "Filter by status");
            AutomationProperties.SetName(search, "Search services");
            Bar = LineUp("Auto,Auto,*,Auto", group, status, search, clear);
            void Refresh() { if (!updating) Changed?.Invoke(); }
            group.SelectionChanged += (_, _) => Refresh();
            status.SelectionChanged += (_, _) => Refresh();
            search.TextChanged += (_, _) => Refresh();
            clear.Click += (_, _) =>
            {
                updating = true;
                group.SelectedIndex = status.SelectedIndex = 0;
                search.Clear();
                updating = false;
                Refresh();
            };
        }

        public MonitoredService[] Apply(MonitoredService[] services)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            string[] choices = ["All groups", .. services.Select(s => s.GroupName).Distinct(comparer).Order(comparer)];
            if (!choices.SequenceEqual(groups))
            {
                var selected = group.SelectedItem as string;
                updating = true;
                groups = choices;
                group.ItemsSource = groups;
                group.SelectedIndex = Math.Max(0, Array.FindIndex(groups, name => comparer.Equals(name, selected)));
                updating = false;
            }
            var query = search.Text?.Trim() ?? "";
            clear.IsEnabled = group.SelectedIndex > 0 || status.SelectedIndex > 0 || query.Length > 0;
            return services.Where(s =>
                (group.SelectedIndex <= 0 || comparer.Equals(s.GroupName, group.SelectedItem as string)) &&
                (status.SelectedIndex <= 0 || s.State == status.SelectedItem as string) &&
                (s.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 s.Url.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
    }
}
