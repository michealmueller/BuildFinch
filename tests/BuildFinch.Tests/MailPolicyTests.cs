using System.Net;
using System.Security.Cryptography;
using DnsClient;

namespace BuildFinch.Tests;

public class MailPolicyTests
{
    static DomainAnswer Answer(params string[] values) => new(DnsState.Found,
        values.Select(v => new DomainRecord(v, 60)).ToArray());

    static readonly SpfContext Sender = SpfContext.Parse("demo+tag@sender.test", "192.0.2.1", "mx.sender.test")!;

    [Theory]
    [InlineData("%{d2}", "example.test")]
    [InlineData("%{ir}.%{v}", "1.2.0.192.in-addr")]
    [InlineData("%{d2r}", "example.mail")]
    [InlineData("%{l+}", "demo.tag")]
    [InlineData("%{L}", "demo%2Btag")]
    [InlineData("%{S}", "demo%2Btag%40sender.test")]
    [InlineData("%{o}", "sender.test")]
    [InlineData("%{h}", "mx.sender.test")]
    [InlineData("%%/%_/%-", "%/ /%20")]
    public async Task DomainMacrosRespectTransformOrderAndCase(string spec, string expected)
    {
        var macros = new SpfMacros(Sender, (_, _) => throw new InvalidOperationException());
        Assert.Equal(expected, await macros.Expand(spec, "mail.example.test"));
    }

    [Fact]
    public async Task Ipv6AndForwardConfirmedPtr()
    {
        var ip = IPAddress.Parse("2001:db8::1");
        var macros = new SpfMacros(new(Address: ip), (owner, type) => Task.FromResult(type switch
        {
            QueryType.PTR => Answer("bad.example.test.", "good.example.test."),
            QueryType.AAAA => Answer(owner.StartsWith("good") ? "2001:db8::1" : "2001:db8::2"),
            _ => throw new InvalidOperationException()
        }));
        Assert.Equal("8.b.d.0.1.0.0.2.ip6", await macros.Expand("%{i8r}.%{v}", "example.test"));
        Assert.Equal("good.example.test", await macros.Expand("%{p}", "example.test"));
    }

    [Theory]
    [InlineData("include:%{d0}.example.test", "Review syntax")]
    [InlineData("include:%{x}.example.test", "Review syntax")]
    [InlineData("exists:%{ir}.example.test", "Needs inputs")]
    [InlineData("include:%{s}.example.test", "Needs inputs")]
    [InlineData("include:bad..example.test", "Review syntax")]
    [InlineData("redirect=example.test redirect=other.test", "Review syntax")]
    [InlineData("ip6:2001:db8::/32 a/24//64 -all redirect=ignored.test", "Published")]
    public async Task InvalidOrUnavailableMacrosDoNotLeakToDns(string term, string status)
    {
        var analysis = new SpfAnalysis(new(), (_, _) => throw new InvalidOperationException());
        Assert.Equal(status, (await analysis.Inspect("mail.test", Answer("v=spf1 " + term))).Status);
    }

    [Fact]
    public async Task CountsRecursiveTermsButDeduplicatesNetworkRequestsAndRedactsContext()
    {
        var queries = new List<(string, Resolver)>();
        var engine = new DomainHealth((owner, type, resolver, _) =>
        {
            queries.Add((owner, resolver));
            return Task.FromResult(type != QueryType.TXT ? new DomainAnswer(DnsState.Missing) : owner switch
            {
                "example.test" => Answer("v=spf1 include:_spf.%{d} include:_spf.%{d} -all"),
                "_spf.example.test" => Answer("v=spf1 redirect=%{l1+}.%{o}"),
                "tag.sender.test" => Answer("v=spf1 a mx -all"),
                _ => new DomainAnswer(DnsState.Missing)
            });
        }, (_, _) => Task.FromResult(new ServiceReading(DateTimeOffset.UtcNow, "Timeout", null, 5, null)));
        var result = await engine.Run("example.test", "", true, TestContext.Current.CancellationToken, Sender);
        var spf = Assert.Single(result.Findings, r => r.Check == "SPF");
        Assert.Equal("Published", spf.Status);
        Assert.Contains("8 DNS terms", spf.Detail);
        Assert.Equal(Resolver.Device, Assert.Single(queries, q => q.Item1 == "tag.sender.test").Item2);
        Assert.DoesNotContain("sender.test", DomainFinding.Report(result.Findings));
        Assert.DoesNotContain(result.Findings, r => r.Check != "SPF" && r.Detail.Contains("sender.test"));
    }

    [Theory]
    [InlineData("v=spf1 redirect=example.test", "Cycle")]
    [InlineData("v=spf1 include:sub.test", "Cycle")]
    [InlineData("v=spf1 mx a a a a a a a a -all", "Published")]
    [InlineData("v=spf1 mx a a a a a a a a a -all", "Lookup risk")]
    [InlineData("unrelated", "Missing policy")]
    public async Task NestedPoliciesShareOneBudget(string nested, string status)
    {
        var analysis = new SpfAnalysis(new(), (_, _) => Task.FromResult(Answer(nested)));
        Assert.Equal(status, (await analysis.Inspect("example.test", Answer("v=spf1 include:sub.test -all"))).Status);
    }

    [Theory]
    [InlineData((int)DnsState.Found, "Quarantine", "sp=quarantine")]
    [InlineData((int)DnsState.Nonexistent, "Reject", "np=reject")]
    [InlineData((int)DnsState.Unavailable, "Unavailable", "lookup failed")]
    public async Task EffectivePolicyUsesExistenceAndStopsAtOrganization(int state, string status, string detail)
    {
        var result = await MailPolicy.Dmarc("mail.example.test", (DnsState)state, owner => Task.FromResult(owner switch
        {
            "_dmarc.mail.example.test" => new DomainAnswer(DnsState.Missing),
            "_dmarc.example.test" => Answer("v=DMARC1; p=none; sp=quarantine; np=reject; psd=n"),
            _ => throw new InvalidOperationException()
        }));
        Assert.Equal(status, result.Status);
        Assert.Contains(detail, result.Detail);
    }

    [Fact]
    public async Task DmarcHonorsTreeLimitAndPublicSuffix()
    {
        var names = new List<string>();
        var result = await MailPolicy.Dmarc("a.b.c.d.e.f.g.h.example.test", DnsState.Found, owner =>
        {
            names.Add(owner);
            return Task.FromResult(owner switch
            {
                "_dmarc.example.test" => Answer("v=DMARC1; p=reject"),
                "_dmarc.test" => Answer("v=DMARC1; p=none; psd=y"),
                _ => new DomainAnswer(DnsState.Missing)
            });
        });
        Assert.Equal(8, names.Count);
        Assert.Equal("_dmarc.d.e.f.g.h.example.test", names[1]);
        Assert.Equal("Reject", result.Status);
        Assert.Contains("Inherited from example.test", result.Detail);
    }

    [Fact]
    public async Task ExactPolicyOrFailureStopsParentLookup()
    {
        foreach (var answer in new[] { Answer("v=DMARC1; p=reject; sp=none"), new DomainAnswer(DnsState.Unavailable) })
        {
            var result = await MailPolicy.Dmarc("mail.example.test", DnsState.Found, owner =>
            {
                Assert.Equal("_dmarc.mail.example.test", owner);
                return Task.FromResult(answer);
            });
            Assert.Equal(answer.Failed ? "Unavailable" : "Reject", result.Status);
        }
    }

    [Theory]
    [InlineData("v=DKIM1; k=ed25519; p=AA==", "Invalid")]
    [InlineData("v=DKIM1; p=AAAA", "Invalid")]
    [InlineData("v=DKIM1; p=???", "Invalid")]
    [InlineData("v=DKIM2; p=AA==", "Invalid")]
    [InlineData("p=AA==;p=BB==", "Invalid")]
    [InlineData("v=DKIM1; p=", "Revoked")]
    [InlineData("v=DKIM1; h=sha1; p=AA==", "Incompatible")]
    public void InvalidSelectorDataIsNotReportedAsPublished(string record, string status) =>
        Assert.Equal(status, MailPolicy.Dkim(Answer(record)).Status);

    [Fact]
    public void PublicKeyFormatsAndTrailingData()
    {
        using var rsa = RSA.Create(2048);
        var bytes = rsa.ExportSubjectPublicKeyInfo();
        Assert.Contains("2048", MailPolicy.Dkim(Answer("p=" + Convert.ToBase64String(bytes))).Detail);
        Assert.Equal("Invalid", MailPolicy.Dkim(Answer("p=" + Convert.ToBase64String([.. bytes, 1]))).Status);
        Assert.Equal("Published", MailPolicy.Dkim(Answer("k=ed25519; p=" +
            Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()))).Status);
    }
}
