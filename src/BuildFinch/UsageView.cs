using Avalonia.Controls;
using static BuildFinch.CostSummary;

namespace BuildFinch;

partial class MainWindow
{
    CancellationTokenSource? usageDialog;

    void ShowUsage(Button from, CostReport report)
    {
        if (api is not ExpoClient expo || costs != report) return;
        usageDialog = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = usageDialog.Token;
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var heading = LineUp("*,Auto", Label("Account usage", 22, Ink, true), close);
        DockPanel.SetDock(heading, Dock.Top);
        var body = new StackPanel { Spacing = 12, Margin = new(0, 12, 0, 0) };
        body.Children.Add(CostNote($"@{report.Owner}   ·   {report.Start:u} to {report.End:u}   ·   USD"));
        if (report.Current is { } period)
        {
            body.Children.Add(Label("Expo build usage before credits", 17, Ink, true));
            const string columns = "2*,0.7*,1*,1*";
            body.Children.Add(LineUp(columns, Label("Worker"), Label("Builds"), Label("Avg. rate"), Label("Usage")));
            foreach (var group in period.Workers.GroupBy(m => m.MetricKey).OrderBy(g => g.Key))
            {
                var metric = group.First();
                var known = group.Count() == 1 && metric.Valid;
                decimal? amount = known ? metric.CostCents / 100m : null;
                body.Children.Add(LineUp(columns, Label(metric.MetricKey[6..].Replace('_', ' '), 13, Ink, true),
                    Label(known ? $"{metric.Quantity:0.##}" : "—"),
                    Label(Money(metric.Quantity > 0 ? amount / metric.Quantity : null)), Label(Money(amount))));
            }
            body.Children.Add(CostNote($"Reported {period.UpdatedAt:u} · Credit allowance {Money(period.Limits?.BuildCreditCents / 100m)} · Remaining {Money(period.Remaining)}"));
            body.Children.Add(CostNote("Project estimates use the average price by platform and worker size. Usage can lag recent builds. A dash indicates missing data."));
        }
        else body.Children.Add(CostNote("Expo did not return worker rates for this cycle."));
        body.Children.Add(Label("Payment history · All services", 17, Ink, true));
        if (!report.CanViewPayments || !access.CanRequestPayments)
            body.Children.Add(CostNote("Expo receipts require owner or admin access. Usage estimates are separate from payments."));
        else
        {
            var history = new StackPanel { Spacing = 8 };
            var load = ActionButton("Load payments");
            var receipts = ActionButton("Expo receipts");
            var statusText = CostNote("Check the original receipt for the amount and currency. Account payments include other services.");
            var linkStatus = CostNote("");
            body.Children.Add(Stack(false, 9, Stack(true, 10, load, receipts), statusText, history, linkStatus));
            receipts.Click += async (_, _) =>
            {
                try { if (await openUri(new Uri("https://expo.dev/settings/receipts"))) return; } catch { }
                linkStatus.Text = "Could not open Expo receipts in your browser.";
            };
            load.Click += async (_, _) =>
            {
                if (!access.CanRequestPayments || costs?.AccountId != report.AccountId) return;
                load.IsEnabled = false;
                history.Children.Clear();
                try
                {
                    var payments = await expo.Payments(report, token);
                    if (token.IsCancellationRequested) return;
                    foreach (var p in payments.Take(12))
                        history.Children.Add(LineUp("*,Auto", Label(p.CreatedAt.ToString("u")), Label(p.Status, 14, Ink, true)));
                    if (payments.Length == 0) history.Children.Add(CostNote("No payments returned."));
                    if (payments.Length > 12) history.Children.Add(CostNote("Showing the latest 12 payments."));
                }
                catch (Exception error)
                {
                    if (token.IsCancellationRequested) return;
                    if (ExpoFailure.Denied(error))
                    {
                        ApplyAccess(access with { PaymentsDenied = true });
                        receipts.IsVisible = load.IsVisible = false;
                    }
                    history.Children.Add(CostNote(ExpoFailure.Denied(error) ? "Payments unavailable. Expo denied access." :
                        ExpoFailure.Network(error) ? "Payments unavailable. Check your connection." : "Payments unavailable. Try again later."));
                }
                finally { load.IsEnabled = access.CanRequestPayments; }
            };
        }
        ShowOverlay(new DockPanel { Children = { heading, new ScrollViewer { Content = body } } }, close, from, 660);
    }
}
