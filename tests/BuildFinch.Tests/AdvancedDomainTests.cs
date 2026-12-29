using DnsClient;
using System.Net;

namespace BuildFinch.Tests;

public class AdvancedDomainTests
{
    static DomainAnswer Found(string text) => new(DnsState.Found, new DomainRecord(text, 10));

    [Theory]
    [InlineData("BIMI1", "v=BIMI1; l=https://example.test/logo.svg; a=", "Published")]
    [InlineData("BIMI1", "v=BIMI1; l=", "Declined")]
    [InlineData("BIMI1", "v=BIMI1; l=http://example.test/logo.svg", "Invalid")]
    [InlineData("TLSRPTv1", "v=TLSRPTv1; rua=mailto:reports@example.test,https://example.test/report", "Published")]
    [InlineData("TLSRPTv1", "v=TLSRPTv1; rua=garbage", "Invalid")]
    [InlineData("STSv1", "v=STSv1; id=123; id=xyz", "Invalid")]
    [InlineData("STSv1", "v=STSv1; id=123-4", "Invalid")]
    [InlineData("STSv1", "unrelated", "Not configured")]
    public void OptionalTxt(string version, string record, string status) =>
        Assert.Equal(status, AdvancedMail.Record("check", version, Found(record)).Status);

    [Theory]
    [InlineData("mx: *.example.test", "Enforcing")]
    [InlineData("mx: mail.example.test", "Enforcing")]
    [InlineData("mx: other.example.test", "Mismatch")]
    [InlineData("mx: *.*.test", "Invalid")]
    [InlineData("", "Invalid")]
    [InlineData("mode: none", "Invalid")]
    public void CompareMailHosts(string pattern, string expected)
    {
        var policy = "version: STSv1\r\nmode: enforce\r\nmax_age: 86400\r\n" + pattern;
        Assert.Equal(expected, AdvancedMail.Policy(policy, Found("10 mail.example.test.")).Status);
    }

    sealed class Responses(Func<Uri, string> body) : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            var url = request.RequestUri!;
            Calls.Add(url);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body(url)) });
        }
    }

    const string Answer = """{"Question":[{"name":"example.test.","type":1}],"TC":false,"CD":false,"Status":0,"AD":true}""";

    [Fact]
    public async Task OnlySelectedServicesReceiveNamesAndReportsStayRedacted()
    {
        var handler = new Responses(url => url.Host switch
        {
            "dns.google" => Answer,
            "data.iana.org" => """{"services":[[["test"],["http://ignored.test/","https://registry.test/rdap/"]]]}""",
            "registry.test" => """{"ldhName":"example.test","events":[{"eventAction":"expiration","eventDate":"2099-01-01T00:00:00Z"}]}""",
            "mta-sts.example.test" => "version: STSv1\nmode: testing\nmx: *.example.test\nmax_age: 60",
            _ => throw new Exception("Unexpected host")
        });
        using var client = new HttpClient(handler);
        var engine = new DomainHealth((name, type, resolver, _) => Task.FromResult(type switch
        {
            QueryType.MX => Found("10 mail.example.test."),
            QueryType.TXT when name.StartsWith("_mta-sts.") => Found("v=STSv1; id=abc"),
            QueryType.A when resolver == Resolver.Google => Found("192.0.2.10"),
            _ => new DomainAnswer(DnsState.Missing)
        }), (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 9, null)), new(client));
        var token = TestContext.Current.CancellationToken;
        var baseline = await engine.Run("example.test", "", true, token);
        Assert.Contains(baseline.Findings, f => f.Check == "DNS propagation" && f.Status == "Differences");
        await engine.Run("192.0.2.1", "", false, token, options: new(true, true, true));
        Assert.Empty(handler.Calls);
        var single = await engine.Run("example.test", "", false, token, options: new(Dnssec: true));
        Assert.Equal("dns.google", Assert.Single(handler.Calls).Host);
        Assert.Contains(single.Findings, f => f.Status == "Validated");
        var scan = await engine.Run("example.test", "", false, token, options: new(Registration: true, Policy: true));
        Assert.Equal(4, handler.Calls.Count);
        Assert.Contains(handler.Calls, u => u.AbsoluteUri == "https://registry.test/rdap/domain/example.test");
        Assert.Contains(handler.Calls, u => u.AbsoluteUri == "https://mta-sts.example.test/.well-known/mta-sts.txt");
        Assert.Contains(scan.Findings, f => f.Status == "Current");
        Assert.Contains(scan.Findings, f => f.Status == "Testing");
        var report = DomainFinding.Report(scan.Findings);
        Assert.DoesNotContain("example.test", report);
        Assert.DoesNotContain("2099", report);
    }

    [Theory]
    [InlineData("true", "false", "Unconfirmed")]
    [InlineData("example.test", "other.test", "Unavailable")]
    [InlineData("0", "2", "Unavailable")]
    [InlineData("false", "true", "Unavailable")]
    [InlineData("AD", "absent", "Unavailable")]
    public async Task DnssecRequiresAnAuthenticatedSuccessfulResponse(string from, string to, string status)
    {
        using var client = new HttpClient(new Responses(_ => Answer.Replace(from, to)));
        var finding = await new DomainServices(client).Dnssec("example.test", TestContext.Current.CancellationToken);
        Assert.Equal(status, finding.Status);
    }
}
