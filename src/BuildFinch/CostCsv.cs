using System.Globalization;
using System.Text;

namespace BuildFinch;

static class CostCsv
{
    // Keep user-controlled labels in one quoted text cell even in spreadsheet apps.
    internal static string Cell(string value)
    {
        var text = value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        if (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public static string Export(CostReport report, string? project)
    {
        var summary = report.Summary(project);
        var csv = new StringBuilder();
        csv.Append("account,project_id,project,period_start_utc,as_of_utc,currency,source,source_updated_utc,coverage,build_id,started_or_created_utc,platform,profile,worker,status,retry_of,estimated_gross_usd,expo_url\r\n");
        var common = new[] { summary.Month.ToString("O"), report.AsOf.ToUniversalTime().ToString("O"),
            "USD", "Estimated from Expo billing usage by worker", summary.Coverage };
        void Row(params string[] values) => csv.Append(string.Join(",", values.Select(Cell))).Append("\r\n");
        if (summary.Lines.Length == 0)
            Row(report.Owner, project ?? "", report.Projects.FirstOrDefault(p => p.Id == project)?.Slug ?? "",
                common[0], common[1], common[2], common[3], "", common[4], "", "", "", "", "", "", "", "", "");
        foreach (var l in summary.Lines)
        {
            Row(report.Owner, l.ProjectId, l.Slug, common[0], common[1], common[2], common[3],
                report.Usage.FirstOrDefault(p => p.Contains(l.Build.When))?.UpdatedAt.ToUniversalTime().ToString("O") ?? "",
                common[4], l.Build.Id, l.Build.When.ToUniversalTime().ToString("O"), l.Platform, l.Profile, l.Worker,
                l.Build.Status, l.Build.ParentBuild?.Id ?? "", l.Amount?.ToString("0.00####", CultureInfo.InvariantCulture) ?? "",
                l.Link.AbsoluteUri);
        }
        return csv.ToString();
    }
}
