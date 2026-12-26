using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static QuantumOps.CostSummary;

namespace QuantumOps;

partial class MainWindow
{
    static ProgressBar CostBar(double percent, string color) => new()
    {
        Value = Math.Clamp(percent, 0, 100), Minimum = 0, Maximum = 100, Height = 9,
        VerticalAlignment = VerticalAlignment.Center, Foreground = Color(color), Background = Color(Line),
        CornerRadius = new(5)
    };

    Border BudgetPanel(CostReport report, string? projectId, CostSummary summary)
    {
        var rule = budgets.Find(report.AccountId, projectId);
        var scope = projectId == null ? "Account" : "Project";
        var percent = rule == null ? null : summary.Total * 100 / rule.Limit;
        var status = rule == null ? "No limit set" : $"{Money(summary.Total)} of {Money(rule.Limit)}";
        var tone = percent >= 100 ? "#AC3041" : percent >= rule?.Thresholds.Min() ? "#98362D" : Accent;
        var text = rule == null ? "Use Set budget to choose a monthly limit and alerts." :
            $"Alerts at {string.Join(", ", rule.Thresholds.Select(n => n + "%"))} · Resets {summary.Month.AddMonths(1):MMM d} UTC";
        var forecast = summary.Forecast is decimal future ? Money(future) : "—";
        var label = Label(forecast, 19, rule != null && summary.Forecast >= rule.Limit ? "#98362D" : Ink, true);
        ToolTip.SetTip(label, "Uses the daily average after three days of complete results with at least one completed build.");
        return Box(Stack(false, 14,
            LineUp("*,Auto", Label($"{scope} budget", 18, Ink, true), Label(status, 15, tone, true)),
            LineUp("*,Auto", CostBar((double)(percent ?? 0), tone),
                Label(percent == null ? "—" : $"{percent:0.#}%", 14, tone, true)),
            LineUp("*,Auto", Label("Month-end forecast", 14, Muted), label),
            CostNote(text)), "White", new(18), 10);
    }

    void BudgetEditor(CostReport report)
    {
        var project = CostProjectId;
        var rule = budgets.Find(report.AccountId, project);
        var name = project == null ? "@" + report.Owner : report.Projects.First(p => p.Id == project).Slug;
        var limit = new TextBox { Watermark = "e.g. 150.00", MaxLength = 14,
            Text = rule?.Limit.ToString("0.00", CultureInfo.InvariantCulture) };
        var levels = new TextBox { MaxLength = 55, Text = string.Join(", ", rule?.Thresholds ?? [80, 100]) };
        AutomationProperties.SetName(limit, "Monthly limit in USD");
        AutomationProperties.SetName(levels, "Alert thresholds");
        var close = ActionButton("Close");
        var save = ActionButton("Save budget", primary: true);
        var remove = ActionButton("Remove budget");
        remove.IsVisible = rule != null;
        var warning = CostNote("", "#AC3041");
        close.Click += (_, _) => HideDetails();
        void Store(MonthlyBudget? value)
        {
            if (costs == null || costs.AccountId != report.AccountId || costs.ActiveId != report.ActiveId)
            {
                warning.Text = "Refresh usage and reopen this dialog.";
                return;
            }
            if (!budgets.Set(report.AccountId, project, value))
            {
                warning.Text = "Could not save. Check local storage.";
                return;
            }
            HideDetails();
            CheckBudgets(costs);
            DrawCosts();
        }
        save.Click += (_, _) =>
        {
            var value = MonthlyBudget.Parse(report, project, limit.Text, levels.Text);
            if (value != null) Store(value);
            else warning.Text = "Enter a positive USD limit with up to two decimals and 1–10 distinct whole percentages from 1 to 100.";
        };
        remove.Click += (_, _) => Store(null);
        var form = Stack(false, 12, LineUp("*,Auto", Label("Monthly budget", 22, Ink, true), close),
            CostNote($"{name} · Calendar month in UTC · Estimated build spend before credits"),
            Label("Limit in USD", 14, Ink, true), limit,
            Label("Alert percentages, separated by commas", 14, Ink, true), levels,
            CostNote("Forecasts and reached thresholds trigger separate alerts. Checks run on refresh for the active account. Limits are saved on this device and do not stop Expo builds."),
            warning, LineUp("*,Auto", remove, save));
        ShowOverlay(new ScrollViewer { Content = form }, close, editBudget, 530);
        limit.Focus();
    }
}
