using System.Net;
using System.Text.Json;
using DnsClient;

namespace QuantumOps;

// Check and Status are controlled labels. Raw DNS data belongs only in Detail.
partial record DomainFinding(string Check, string Status, string Detail)
{
    public static string Report(IEnumerable<DomainFinding> findings) =>
        JsonSerializer.Serialize(findings.Select(f => new { f.Check, f.Status }),
            new JsonSerializerOptions { WriteIndented = true });
}

record DomainScan(DomainFinding[] Findings, string[] Addresses);

sealed class DomainHealth(DomainQuery query, Func<Uri, CancellationToken, Task<ServiceReading>> https)
{
    public static DomainHealth Create() => new(new DomainDns().Query,
        (uri, stop) => ServiceProbe.Check(uri, stop, inspection: new WebInspection()));

    public async Task<DomainScan> Run(string input, string selector, bool compare, CancellationToken stop,
        SpfContext? context = null)
    {
        var host = DomainInput.Host(input);
        if (host == null || !DomainInput.Selector(host, selector)) throw new ArgumentException();
        bool ip = IPAddress.TryParse(host, out var address);
        var name = ip ? DomainInput.Reverse(address!) : host;
        QueryType[] types = ip ? [QueryType.PTR] :
            [QueryType.A, QueryType.AAAA, QueryType.CNAME, QueryType.MX, QueryType.NS, QueryType.SOA, QueryType.TXT];
        var lookups = new Dictionary<(string, QueryType, Resolver), Task<DomainAnswer>>();
        Task<DomainAnswer> Get(string domain, QueryType type, Resolver resolver = Resolver.Device)
        {
            stop.ThrowIfCancellationRequested();
            var key = (domain, type, resolver);
            if (!lookups.TryGetValue(key, out var task))
                lookups[key] = task = query(domain, type, resolver, stop);
            return task;
        }
        var site = https(new UriBuilder("https", host).Uri, stop);
        var local = types.ToDictionary(t => t, t => Get(name, t));
        if (!ip) _ = Get("_dmarc." + host, QueryType.TXT);
        var dkim = selector.Length == 0 ? null : Get($"{selector}._domainkey.{host}", QueryType.TXT);
        if (compare)
            foreach (var type in types)
                foreach (var resolver in new[] { Resolver.Cloudflare, Resolver.Google })
                    _ = Get(name, type, resolver);

        // Nested policy queries can contain sender data and must never become comparison or raw DNS rows.
        var visible = lookups.ToArray();
        var rows = new List<DomainFinding>();
        var web = await site;
        string http = web.Status is int statusCode ? $"HTTP {statusCode}" : web.Result switch
        {
            "Timeout" or "TLS failure" or "Connection failed" or "DNS failure" => web.Result,
            _ => "Unavailable"
        };
        rows.Add(new("HTTPS", http, $"{host} · {web.Milliseconds} ms · Redirects are not followed."));
        rows.Add(new("TLS certificate", web.Status != null ? web.Expiring ? "Expires soon" : "Valid" :
            web.Result == "TLS failure" ? "TLS failure" : "Unavailable",
            web.Expires is { } expiry ? $"Expires {expiry:u}. Check renewal before this date." :
            "No expiry received. Check the hostname, connection and device clock.") { Comparison = web.Expires?.ToString("O") });
        rows.AddRange(web.Inspection);
        if (web.Status == null) rows.Add(new("Response headers", "Unavailable", "Retry after HTTPS responds."));
        if (!ip)
        {
            rows.Add(MailPolicy.Mx(await local[QueryType.MX]));
            var spf = new SpfAnalysis(context ?? new(), (owner, type) => Get(owner, type));
            var txt = await local[QueryType.TXT];
            rows.Add(await spf.Inspect(host, txt));
            rows.Add(await MailPolicy.Dmarc(host, txt.State, owner => Get(owner, QueryType.TXT)));
            rows.Add(MailPolicy.Dkim(dkim == null ? null : await dkim));
        }
        foreach (var ((owner, type, resolver), task) in visible)
        {
            var answer = await task;
            var baseline = await local[type];
            var label = owner != name ? (owner.StartsWith("_dmarc.") ? "DMARC TXT" : "DKIM TXT") :
                resolver == Resolver.Device ? type.ToString() : $"{resolver} · {type}";
            var status = answer.State.ToString();
            if (resolver != Resolver.Device && !answer.Failed && !baseline.Failed)
                status += answer.State == baseline.State && answer.Values.Order().SequenceEqual(baseline.Values.Order())
                    ? " · Matches device" : " · Differs from device";
            var detail = answer.State switch
            {
                DnsState.Found => string.Join("\n", answer.Records.Select(r => $"{r.Value}  ·  TTL {r.Ttl}s")),
                DnsState.Missing => "No records of this type.",
                DnsState.Nonexistent => "This DNS name does not exist.",
                _ => "Check resolver access and retry."
            };
            rows.Add(new(label, status, detail) { Records = answer.Records });
        }
        stop.ThrowIfCancellationRequested();
        return new(rows.ToArray(), ip ? [] : (await local[QueryType.A]).Values
            .Where(DomainInput.PublicV4).Distinct().ToArray());
    }

    public async Task<DomainFinding[]> Reputation(string address, Resolver resolver, CancellationToken stop)
    {
        if (!DomainInput.PublicV4(address)) throw new ArgumentException();
        string reversed = string.Join(".", address.Split('.').Reverse());
        return await Task.WhenAll(Check("PSBL", "psbl.surriel.com"), Check("DroneBL", "dnsbl.dronebl.org"));

        async Task<DomainFinding> Check(string provider, string zone)
        {
            var label = $"{provider} · {resolver}";
            Task<DomainAnswer> Ask(string prefix) => query($"{prefix}.{zone}", QueryType.A, resolver, stop);
            DomainFinding Failure(params DomainAnswer[] answers) => new(label,
                answers.Any(a => a.State == DnsState.Restricted) ? "Restricted" : "Unavailable",
                "Could not verify the provider reply. Try another resolver if your network allows it.");

            // RFC 5782 controls guard against filtered or wildcard answers.
            var positive = await Ask("2.0.0.127");
            var negative = await Ask("1.0.0.127");
            string expected = provider == "DroneBL" ? "127.0.0.1" : "127.0.0.2";
            if (positive.State != DnsState.Found || !positive.Values.SequenceEqual([expected]) ||
                negative.State != DnsState.Nonexistent) return Failure(positive, negative);
            var result = await Ask(reversed);
            string scope = provider == "PSBL" ? "Spam trap activity" : "Network abuse";
            if (result.State == DnsState.Nonexistent)
                return new(label, "Not listed", $"{scope} · No entry for this IP on this list.");
            if (result.State != DnsState.Found || result.Records.Length == 0) return Failure(result);
            foreach (var value in result.Values)
            {
                if (!IPAddress.TryParse(value, out var ip) || ip.GetAddressBytes() is not [127, 0, 0, var code] ||
                    (provider == "PSBL" ? code != 2 : code is not (3 or >= 5 and <= 19 or 255)))
                    return Failure(result);
            }
            return new(label, "Listed", $"{scope} · {string.Join(", ", result.Values)}. Review the provider’s listing before taking action.");
        }
    }
}
