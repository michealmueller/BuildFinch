using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static BuildFinch.CostSummary;

namespace BuildFinch;

partial class MainWindow
{
    readonly BudgetBook budgets;
    readonly StackPanel costBody = new() { Spacing = 14 };
    readonly ScrollViewer costScroll = new();
    readonly TextBlock costStatus = Label("", 13, Muted);
    readonly ComboBox costScope = Filter(180, "Current project", "Whole account");
    readonly ComboBox grouping = Filter(154, "Project", "Build profile", "Platform", "Worker type");
    readonly Button exportCosts = ActionButton("Export CSV");
    readonly Button editBudget = ActionButton("Set budget", primary: true);
    readonly Button costRefresh = ActionButton("Refresh");
    CancellationTokenSource? costRequest;
    CostReport? costs;
    string? CostProjectId => costScope.SelectedIndex == 1 ? null : costs?.ActiveId;
    int costLimit = 8;
    int groupLimit = 8;

    Control SetupCosts()
    {
        Avalonia.Automation.AutomationProperties.SetName(costScope, "Cost scope");
        Avalonia.Automation.AutomationProperties.SetName(grouping, "Cost breakdown");
        var header = Stack(false, 10, LineUp("*,Auto,Auto,Auto,Auto", Label("Costs & budgets", 29, Ink, true),
            costScope, exportCosts, editBudget, costRefresh), costStatus);
        header.Margin = new(0, 0, 0, 16);
        DockPanel.SetDock(header, Dock.Top);
        costScroll.Content = costBody;
        costScope.SelectionChanged += (_, _) =>
        {
            costScroll.Offset = default;
            costLimit = groupLimit = 8;
            var index = costScope.SelectedIndex == 1 ? 0 : 1;
            if (grouping.SelectedIndex != index) grouping.SelectedIndex = index;
            else DrawCosts();
        };
        grouping.SelectedIndex = 1;
        grouping.SelectionChanged += (_, _) => { groupLimit = 8; DrawCosts(); };
        editBudget.Click += (_, _) => { if (costs != null) BudgetEditor(costs); };
        exportCosts.Click += async (_, _) => await ExportCosts();
        costRefresh.Click += async (_, _) => await Load(false);
        CostMessage("Checking Expo access…");
        return new DockPanel { Margin = new(30, 20, 30, 18), Children = { header, costScroll } };
    }

    void CancelCosts()
    {
        costRequest?.Cancel();
        costRequest = null;
    }

    void ResetCosts()
    {
        CancelCosts();
        CostMessage("Checking Expo access…");
        costScope.SelectedIndex = 0;
        grouping.SelectedIndex = 1;
        costScroll.Offset = default;
        costLimit = groupLimit = 8;
    }

    void CostMessage(string message)
    {
        if (usageDialog != null || trigger == editBudget) HideDetails();
        costs = null;
        costBody.Children.Clear();
        costStatus.Text = message;
        costScope.IsEnabled = editBudget.IsEnabled = exportCosts.IsEnabled = false;
        costRefresh.IsEnabled = costRequest == null;
    }

    void RefreshCosts()
    {
        CancelCosts();
        if (lifetime.IsCancellationRequested) return;
        if (offline || api is not ExpoClient expo || path.Length == 0)
        {
            CostMessage(offline ? "Offline · Reconnect to Expo to view costs. Budget checks are paused." :
                "Connect to Expo to view build usage and budgets.");
            return;
        }
        if (!access.CanRequestUsage)
        {
            CostMessage(access.Account == null ? "Account permissions unavailable. Refresh to retry." :
                "Expo denied usage access. Check your account role and token permissions.");
            return;
        }
        if (current != Section.Costs && !budgets.Watches(selected.Owner))
        {
            CostMessage("Open Costs to load usage.");
            return;
        }
        costRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if (costs == null) CostMessage("Loading Expo build usage…");
        else { costRefresh.IsEnabled = false; costStatus.Text = "Refreshing Expo usage…"; }
        _ = ReadCosts(expo, path, costRequest);
    }

    async Task ReadCosts(ExpoClient expo, string source, CancellationTokenSource request)
    {
        try
        {
            var report = await expo.ReadCosts(source, DateTimeOffset.UtcNow, request.Token, access.Account?.Id);
            if (request != costRequest || source != path || report.ActiveId != selected.Id) return;
            if (report.AccountId != access.Account?.Id || !access.CanRequestUsage)
                throw new UnauthorizedAccessException();
            report = report with { CanViewPayments = report.CanViewPayments && access.CanRequestPayments };
            ApplyAccess(access with { Usage = UsageState.Available,
                PaymentsDenied = access.PaymentsDenied || access.CanRequestPayments && !report.CanViewPayments });
            if ((usageDialog != null || trigger == editBudget) &&
                (costs?.CanViewPayments != report.CanViewPayments || costs?.AccountId != report.AccountId)) HideDetails();
            costs = report;
            CheckBudgets(report);
            DrawCosts();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or HttpRequestException or InvalidDataException
            or OperationCanceledException or System.Text.Json.JsonException or IOException or FormatException or OverflowException)
        {
            if (request != costRequest) return;
            if (!request.IsCancellationRequested) sessionLog.History.Record(DiagnosticCode.CostsFailed);
            var denied = ExpoFailure.Denied(e);
            ApplyAccess(access with { Usage = denied ? UsageState.Denied : UsageState.Unavailable });
            CostMessage(denied ? "Expo denied usage access. Check your account role and token permissions." :
                ExpoFailure.Network(e) ? "Cannot reach Expo. Check your connection and refresh. Budget checks are paused." :
                "Build usage unavailable. Check your Expo plan and refresh. Budget checks are paused.");
        }
        finally
        {
            if (costRequest == request)
            {
                costRequest = null;
                costRefresh.IsEnabled = true;
            }
            request.Dispose();
        }
    }

    void CheckBudgets(CostReport report)
    {
        var alerts = budgets.Evaluate(report);
        if (alerts.Count == 0) return;
        activity.RecordBudgets(alerts);
        if (alerts.Count == 1) Publish(alerts);
        else
        {
            var reached = alerts.Count(a => a.Title == "Budget threshold reached");
            Publish([new ActivityItem("Monthly budget alerts",
                $"{reached} thresholds reached · {alerts.Count - reached} forecast warnings. See Notifications.",
                report.AsOf, alerts.Any(a => a.Failure))]);
        }
    }

    async Task ExportCosts()
    {
        if (costs is not { } report || picking) return;
        var id = CostProjectId;
        picking = true;
        try
        {
            var filename = await pickFile(new FilePickerSaveOptions
            {
                Title = "Export estimated build costs", DefaultExtension = "csv",
                SuggestedFileName = $"BuildFinch-{(id == null ? "account" : "project")}-{report.Month:yyyy-MM}.csv",
                FileTypeChoices = [new("CSV") { Patterns = ["*.csv"] }]
            });
            if (filename == null || lifetime.IsCancellationRequested) return;
            if (costs != report) { costStatus.Text = "Usage changed. Export again for the latest data."; return; }
            await File.WriteAllTextAsync(filename, CostCsv.Export(report, id));
            if (costs == report) costStatus.Text = "Estimated build costs exported to CSV.";
        }
        catch (Exception) { sessionLog.History.Record(DiagnosticCode.ExportFailed); costStatus.Text = "Could not export CSV. Choose a writable location."; }
        finally { picking = false; }
    }

    static TextBlock CostNote(string text, string color = Muted) => new()
        { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Color(color) };

    void DrawCosts()
    {
        if (costs is not { } report) return;
        var id = CostProjectId;
        var s = report.Summary(id);
        var name = id == null ? "@" + report.Owner : report.Projects.First(p => p.Id == id).Slug;
        costBody.Children.Clear();
        costScope.IsEnabled = editBudget.IsEnabled = exportCosts.IsEnabled = true;
        costStatus.Text = $"{name}   ·   {s.Month:MMM d} – {report.AsOf:MMM d, yyyy} UTC   ·   USD estimates before credits   ·   {s.Coverage}   ·   Refreshed {report.AsOf.LocalDateTime:t}";
        if (!s.Complete)
            costBody.Children.Add(CostNote("Partial coverage · Missing worker prices or incomplete history. Totals, forecasts and alerts require complete data.", "#98362D"));
        Border Metric(string title, string value, string caption, string color = Ink) =>
            Box(Stack(false, 5, Label(title, 13, Muted, true), Label(value, 25, color, true),
                Label(caption, 12, Muted)), "White", new(15, 13), 10);
        costBody.Children.Add(LineUp("*,*,*,*,*",
            Metric("Month to date", Money(s.Total), $"{s.Lines.Length} completed builds", Accent),
            Metric("Change vs last month", Delta(s.Change), s.AtCurrentRates ? "At current rates" : "Same point last month",
                s.Change > 0 ? "#98362D" : s.Change < 0 ? "#087253" : Ink),
            Metric("Cost per success", Money(s.PerSuccess), $"{s.Succeeded} successful builds"),
            Metric("Failed builds", Money(s.Failed), $"{s.Lines.Count(l => l.Failed)} failures", s.Failed > 0 ? "#AC3041" : Ink),
            Metric("Retry builds", Money(s.Retries), $"{s.Lines.Count(l => l.Retry)} retries", "#6B50AE")));
        costBody.Children.Add(LineUp("*,*", BudgetPanel(report, id, s), CyclePanel(report)));
        if (budgets.Warning != null) costBody.Children.Add(CostNote(budgets.Warning, "#98362D"));
        costBody.Children.Add(Breakdown(s));
        costBody.Children.Add(AffectedBuilds(s));
        costBody.Children.Add(CostNote("Estimates use Expo’s average cost per worker class for each cycle. Cancellations before worker start count as free. A failed retry appears in both categories and counts once in the total. No invoice data is stored."));
    }

    Border CyclePanel(CostReport report)
    {
        var usage = report.Current;
        var stamp = usage == null ? "Detailed build usage unavailable for this account or plan." :
            $"Expo usage updated {usage.UpdatedAt.UtcDateTime:MMM d, HH:mm} UTC · Final invoice may differ.";
        Control Item(string title, decimal? amount) => Stack(false, 5,
            Label(title, 12, Muted, true), Label(Money(amount), 20, Ink, true));
        var details = ActionButton("Usage details");
        details.Click += (_, _) => ShowUsage(details, report);
        return Box(Stack(false, 10,
            LineUp("*,Auto", Label("Expo billing cycle", 18, Ink, true), details),
            Label($"{report.Start:MMM d, yyyy} – {report.End:MMM d, yyyy}   ·   @{report.Owner}", 13, Muted),
            LineUp("*,*,*", Item("Reported usage", usage?.Gross), Item("Credits left", usage?.Remaining),
                Item("Est. overage", report.Overage)), CostNote(stamp)), "White", new(18), 10);
    }

    Border Breakdown(CostSummary summary)
    {
        var list = new StackPanel { Spacing = 11 };
        if (grouping.Parent is Panel oldHeader) oldHeader.Children.Remove(grouping);
        list.Children.Add(LineUp("*,Auto", Label("Estimated spend", 18, Ink, true), grouping));
        var groups = summary.Groups(grouping.SelectedIndex switch
        {
            0 => l => l.Slug, 1 => l => l.Profile, 2 => l => l.Platform, _ => l => l.Worker
        });
        const string widths = "1.5*,0.6*,2*,0.7*,0.8*";
        TextBlock Head(string title) => Label(title, 12, Muted, true);
        list.Children.Add(LineUp(widths, Head(grouping.SelectedItem?.ToString()?.ToUpperInvariant() ?? "GROUP"),
            Head("BUILDS"), Head("SHARE OF MONTH"), Head("COST"), Head("CHANGE")));
        foreach (var g in groups.Take(groupLimit))
        {
            var share = summary.Total > 0 && g.Total != null ? (double)(g.Total.Value / summary.Total.Value * 100) : 0;
            var label = Label(g.Name, 14, Ink, true);
            ToolTip.SetTip(label, g.Name);
            list.Children.Add(LineUp(widths, label, Label(g.Count.ToString()),
                CostBar(share, Accent), Label(Money(g.Total)), Label(Delta(g.Change), 14,
                    g.Change > 0 ? "#98362D" : g.Change < 0 ? "#087253" : Muted, true)));
        }
        if (groups.Length == 0) list.Children.Add(CostNote("No completed builds in these periods."));
        if (groups.Length > groupLimit)
        {
            var moreGroups = ActionButton("Show more groups");
            moreGroups.Click += (_, _) => { groupLimit += 20; DrawCosts(); };
            list.Children.Add(moreGroups);
        }
        list.Children.Add(CostNote(summary.AtCurrentRates ?
            "Earlier prices are missing. Changes compare both months at current rates. Month-to-date spend uses each build’s own cycle." :
            summary.Comparable ? "Largest increases first, compared with the same point last month." :
            "Comparison unavailable until both periods have complete coverage."));
        return Box(list, "White", new(18), 10);
    }

    Border AffectedBuilds(CostSummary summary)
    {
        var list = new StackPanel { Spacing = 9 };
        var rows = summary.Lines.Where(l => l.Failed || l.Retry).ToArray();
        list.Children.Add(Label($"Failures & retries ({rows.Length})", 18, Ink, true));
        if (rows.Length == 0) list.Children.Add(CostNote("No failures or retries in the available history."));
        foreach (var line in rows.Take(costLimit))
        {
            var open = ActionButton("Open in Expo");
            open.Click += async (_, _) =>
            {
                try { if (await openUri(line.Link)) return; } catch { }
                costStatus.Text = "Could not open Expo in your browser.";
            };
            var outcome = line.Failed ? (line.Retry ? "Failed retry" : "Failed") : "Retry";
            list.Children.Add(LineUp("1.4*,1.2*,1*,0.8*,1*,Auto", Label(line.Slug, 14, Ink, true),
                Label($"{line.Platform} · {line.Profile}"), Label(outcome, 13, line.Failed ? "#AC3041" : Muted),
                Label(Money(line.Amount)), Label($"{line.Build.When.UtcDateTime:MMM d, HH:mm}", 13, Muted), open));
        }
        if (rows.Length > costLimit)
        {
            var moreRows = ActionButton("Show more builds");
            moreRows.Click += (_, _) => { costLimit += 12; DrawCosts(); };
            list.Children.Add(moreRows);
        }
        return Box(list, "White", new(18), 10);
    }
}
