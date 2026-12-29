using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using DnsClient;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static DomainAnswer Found(params string[] values) =>
        new(DnsState.Found, values.Select(v => new DomainRecord(v, 60)).ToArray());

    static Task<ServiceReading> FixtureHttps(Uri uri, CancellationToken stop) =>
        Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "HTTP 200", 200, 42, DateTimeOffset.UtcNow.AddDays(30)));

    [Theory]
    [InlineData("TÉST.example.", "xn--tst-bma.example")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("https://example.org", null)]
    [InlineData("user@example.org", null)]
    [InlineData("example.org:443", null)]
    [InlineData("example.org/secret", null)]
    [InlineData("127.1", null)]
    [InlineData("example..org", null)]
    public void ValidateDomainTargets(string text, string? expected) => Assert.Equal(expected, DomainInput.Host(text));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("10.1.1.1")]
    [InlineData("192.168.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("172.31.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("192.0.2.5")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("::ffff:1.2.3.4")]
    public async Task BlocklistsSkipUnsupportedTargets(string ip)
    {
        var engine = new DomainHealth((_, _, _, _) => throw new InvalidOperationException(), FixtureHttps);
        await Assert.ThrowsAsync<ArgumentException>(() => engine.Reputation(ip, Resolver.Device, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DomainScanIsPartialPrivateAndDoesNotContactBlocklists()
    {
        var calls = new List<(string, QueryType, Resolver)>();
        var engine = new DomainHealth((name, type, resolver, _) =>
        {
            calls.Add((name, type, resolver));
            return Task.FromResult(type switch
            {
                QueryType.A => Found("1.2.3.4", "10.0.0.1"),
                QueryType.AAAA => new(DnsState.Unavailable),
                QueryType.MX => Found("0 ."),
                QueryType.TXT when name.StartsWith("_dmarc.") => Found("v=DMARC1; p=reject"),
                QueryType.TXT => Found("sensitive", "v=spf1 mx -all"),
                _ => new(DnsState.Missing)
            });
        }, FixtureHttps);
        var scan = await engine.Run("example.test", "", false, TestContext.Current.CancellationToken);
        Assert.Equal(["1.2.3.4"], scan.Addresses);
        Assert.All(calls, c => { Assert.EndsWith("example.test", c.Item1); Assert.Equal(Resolver.Device, c.Item3); });
        Assert.Equal(calls.Count, calls.Distinct().Count());
        var report = DomainFinding.Report(scan.Findings);
        foreach (string value in new[] { "Unavailable", "Valid", "Null MX", "Reject", "Unchecked" })
            Assert.Contains(value, report);
        foreach (string value in new[] { "example.test", "1.2.3.4", "sensitive", "v=spf1" })
            Assert.DoesNotContain(value, report);
        calls.Clear();
        await engine.Run("example.test", "mail", true, TestContext.Current.CancellationToken);
        Assert.Contains(("mail._domainkey.example.test", QueryType.TXT, Resolver.Device), calls);
        Assert.Contains(("example.test", QueryType.MX, Resolver.Cloudflare), calls);
        Assert.Contains(("example.test", QueryType.MX, Resolver.Google), calls);
    }

    [Theory]
    [InlineData("positive", "Unavailable", "Unavailable")]
    [InlineData("wildcard", "Unavailable", "Unavailable")]
    [InlineData("refused", "Restricted", "Restricted")]
    [InlineData("missing", "Unavailable", "Unavailable")]
    [InlineData("unknown", "Unavailable", "Unavailable")]
    [InlineData("clean", "Not listed", "Not listed")]
    [InlineData("listed", "Listed", "Listed")]
    [InlineData("drone", "Unavailable", "Listed")]
    public async Task ReputationRequiresWorkingControls(string test, string psbl, string drone)
    {
        int requests = 0;
        var engine = new DomainHealth((name, type, resolver, _) =>
        {
            Assert.Equal(Resolver.Device, resolver);
            Assert.Equal(QueryType.A, type);
            if (name.StartsWith("2.0.0.127.")) return Task.FromResult(test == "positive"
                ? new DomainAnswer(DnsState.Nonexistent) : Found(name.EndsWith("dnsbl.dronebl.org") ? "127.0.0.1" : "127.0.0.2"));
            if (name.StartsWith("1.0.0.127.")) return Task.FromResult(test == "wildcard"
                ? Found("127.0.0.2") : new DomainAnswer(DnsState.Nonexistent));
            Assert.StartsWith("4.3.2.1.", name);
            requests++;
            return Task.FromResult(test switch
            {
                "refused" => new(DnsState.Restricted),
                "missing" => new(DnsState.Missing),
                "unknown" => Found("127.255.255.254"),
                "clean" => new(DnsState.Nonexistent),
                "drone" => Found("127.0.0.8"),
                _ => Found(name.EndsWith("psbl.surriel.com") ? "127.0.0.2" : "127.0.0.3")
            });
        }, FixtureHttps);
        var rows = await engine.Reputation("1.2.3.4", Resolver.Device, TestContext.Current.CancellationToken);
        Assert.Equal(test is "positive" or "wildcard" ? 0 : 2, requests);
        Assert.Equal(psbl, rows[0].Status);
        Assert.Equal(drone, rows[1].Status);
    }

    [Fact]
    public async Task ReverseLookupUsesPtrAndRedactsTheAnswer()
    {
        var engine = new DomainHealth((name, type, resolver, _) =>
        {
            Assert.Equal("1.2.0.192.in-addr.arpa", name);
            Assert.Equal(QueryType.PTR, type);
            return Task.FromResult(Found("private.example.test."));
        }, FixtureHttps);
        var result = await engine.Run("192.0.2.1", "", false, TestContext.Current.CancellationToken);
        Assert.Contains(result.Findings, f => f.Check == "PTR" && f.Detail.Contains("TTL 60s"));
        Assert.DoesNotContain("private", DomainFinding.Report(result.Findings));
        Assert.False(DomainInput.Selector("example.test", "s..bad"));
        Assert.False(DomainInput.Selector("example.test", "bad@host"));
        Assert.True(DomainInput.Selector("example.test", "spring.mail"));
    }

    [Fact]
    public async Task ResolverChoiceAppliesToControlsAndTargetsWithoutFallback()
    {
        var engine = new DomainHealth((name, type, resolver, _) =>
        {
            Assert.Equal(Resolver.Cloudflare, resolver);
            if (name.StartsWith("2.0.0.127."))
                return Task.FromResult(name.EndsWith("dnsbl.dronebl.org")
                    ? Found("127.0.0.1") : new DomainAnswer(DnsState.Missing));
            Assert.False(name == "4.3.2.1.psbl.surriel.com");
            return Task.FromResult(new DomainAnswer(DnsState.Nonexistent));
        }, FixtureHttps);
        var result = await engine.Reputation("1.2.3.4", Resolver.Cloudflare, TestContext.Current.CancellationToken);
        Assert.Equal("Unavailable", result[0].Status);
        Assert.Equal("Not listed", result[1].Status);
    }

    [Fact]
    public async Task DomainCancellationStopsPendingLookups()
    {
        using var cancel = new CancellationTokenSource();
        var engine = new DomainHealth(async (_, _, _, stop) =>
        {
            await Task.Delay(Timeout.Infinite, stop);
            return new(DnsState.Missing);
        }, FixtureHttps);
        var pending = engine.Run("example.test", "", false, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task MailFindingsExplainPolicyLimits()
    {
        Task<DomainFinding> Inspect(params string[] policies) =>
            new SpfAnalysis(new(), (_, _) => Task.FromResult(Found("v=spf1 -all"))).Inspect("mail.test", Found(policies));
        Assert.Equal("Duplicate", (await Inspect("v=spf1", "v=spf1 -all")).Status);
        Assert.Equal("Review syntax", (await Inspect("v=spf1 ip4:192.0.2.1/44")).Status);
        Assert.Equal("Lookup risk", (await Inspect("v=spf1 " + string.Concat(Enumerable.Repeat("mx ", 11)))).Status);
        Assert.Equal("Published", (await Inspect("v=spf1 a mx include:example.test -all")).Status);
        Assert.Equal("Revoked", MailPolicy.Dkim(Found("v=DKIM1; p=")).Status);
        Assert.Equal("Monitor", (await MailPolicy.Dmarc("mail.test", DnsState.Found,
            _ => Task.FromResult(Found("v=DMARC1; p=none")))).Status);
        Assert.Equal("Absent", MailPolicy.Mx(new(DnsState.Missing)).Status);
        Assert.Equal("Invalid", MailPolicy.Mx(Found("0 .", "10 mail.example.test.")).Status);
    }

    [AvaloniaFact]
    public async Task DomainHealthOpensWithoutExpoAndValidatesBeforeContact()
    {
        var dir = Directory.CreateTempSubdirectory();
        var window = Launch(new Vault { FailRead = true }, dir, openExpo: false);
        try
        {
            await Until(() => Buttons(window, "Open Domain Health").Length == 1);
            Press(window, "Open Domain Health");
            CaptureGuide(window, "Domain");
            var check = Assert.Single(Buttons(window, "Check reputation"));
            Assert.False(check.IsEnabled);
            Find<TextBox>(window).Single(t => t.Watermark == "Domain or IP address").Text = "https://example.test";
            await Until(() => Has(window, "Ready."));
            Press(window, "Run checks");
            Assert.True(Has(window, "without a URL"));
            Find<TextBox>(window).Single(t => t.Watermark == "Public sending IPv4 address").Text = "1.2.3.4";
            await Until(() => check.IsEnabled);
            Assert.True(Has(window, "sends 1.2.3.4"));
            var resolver = Find<ComboBox>(window).Single(c =>
                Avalonia.Automation.AutomationProperties.GetName(c) == "Reputation DNS resolver");
            Assert.Equal(Resolver.Device, resolver.SelectedItem);
            resolver.SelectedItem = Resolver.Cloudflare;
            Assert.True(Has(window, "through Cloudflare"));
            Press(window, "Back to Home");
            Assert.Single(Buttons(window, "Open Domain Health"));
        }
        finally { window.Quit(); dir.Delete(true); }
    }
}
