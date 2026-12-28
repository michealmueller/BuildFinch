namespace QuantumOps.Tests;

public class DomainDashboardTests
{
    [Fact]
    public void HeaderAnalysisChecksValuesAndRedactsDetails()
    {
        using var response = new HttpResponseMessage { Content = new StringContent("example", null, "text/html") };
        response.Headers.Add("Strict-Transport-Security", "max-age=0");
        response.Headers.Add("X-Content-Type-Options", "nosniff");
        response.Headers.Add("Content-Security-Policy", "default-src https://private.example.test");
        var inspection = new WebInspection();
        inspection.Headers(response);
        var rows = inspection.Results;
        Assert.Contains(rows, r => r.Check == "Strict-Transport-Security" && r.Status == "Review");
        Assert.Contains(rows, r => r.Check == "X-Content-Type-Options" && r.Level == FindingLevel.Passed);
        Assert.Contains(rows, r => r.Check == "Referrer-Policy" && r.Status == "Missing");
        Assert.DoesNotContain("private", DomainFinding.Report(rows));
    }

    [Fact]
    public void DeltasIgnoreCacheAndTimingAndDoNotInventRemovals()
    {
        DomainFinding Record(params string[] values) => new("TXT", "Found", "")
            { Records = values.Select((v,i) => new DomainRecord(v, i)).ToArray() };
        var old = Record("one", "two");
        Assert.Empty(DomainFinding.Changes([old], [Record("two", "one")]));
        Assert.Equal(["TXT · Added three", "TXT · Removed one"], DomainFinding.Changes([old], [Record("two", "three")]));
        var unavailable = old with { Status = "Unavailable", Records = [] };
        Assert.Equal(FindingLevel.Unavailable, unavailable.Level);
        Assert.Single(DomainFinding.Changes([old], [unavailable]));
        Assert.Single(DomainFinding.Changes([new("Certificate chain", "Valid", "") { Comparison = "old" }],
            [new("Certificate chain", "Valid", "") { Comparison = "new" }]));
    }
}
