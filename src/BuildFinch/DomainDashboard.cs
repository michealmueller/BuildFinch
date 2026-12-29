using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace BuildFinch;

enum FindingLevel { Passed, Warning, Failed, Unavailable, Info }

partial record DomainFinding
{
    public DomainRecord[]? Records { get; init; }
    public string? Comparison { get; init; }
    public string Section => Records != null ? "DNS" : Check switch
    {
        "SPF" or "DKIM" or "DMARC" or "Mail exchange" or "BIMI" or "MTA-STS" or "TLS-RPT" or "MTA-STS policy" => "Email",
        "DNS propagation" or "DNSSEC" or "Registration" => "DNS",
        "HTTPS" or "TLS certificate" or "Certificate chain" => "HTTPS and certificates",
        _ when Check.StartsWith("PSBL") || Check.StartsWith("DroneBL") => "IP reputation",
        _ => "Security headers"
    };
    public FindingLevel Level => Status switch
    {
        "Restricted" or "Unavailable" or "Timeout" or "Connection failed" or "DNS failure" => FindingLevel.Unavailable,
        "Listed" or "Invalid" or "TLS failure" or "Duplicate" or "Revoked" or "Cycle" or "Lookup risk" or
            "Missing policy" or "Incompatible" or "Nonexistent" when Records == null => FindingLevel.Failed,
        "Not listed" or "Valid" or "Present" or "Published" or "Reject" or "Quarantine" => FindingLevel.Passed,
        "Validated" or "Consistent" or "Current" or "Enforcing" => FindingLevel.Passed,
        "Unchecked" or "Null MX" or "Absent" or "Not configured" or "Declined" or "Disabled" => FindingLevel.Info,
        _ when Records != null && Status.Contains("Differs") => FindingLevel.Warning,
        _ when Records != null => Status.StartsWith("Found") ? FindingLevel.Passed : FindingLevel.Info,
        _ when Status.StartsWith("HTTP 2") => FindingLevel.Passed,
        _ when Status.StartsWith("HTTP 5") => FindingLevel.Failed,
        _ => FindingLevel.Warning
    };

    public static string[] Changes(DomainFinding[] previous, DomainFinding[] current)
    {
        var changes = new List<string>();
        foreach (var row in current)
        {
            var before = previous.FirstOrDefault(p => p.Check == row.Check);
            if (before == null) { changes.Add($"{row.Check} · New check · {row.Status}"); continue; }
            if (before.Status != row.Status)
                changes.Add($"{row.Check} · {before.Status} → {row.Status}");
            if (before.Level == FindingLevel.Unavailable || row.Level == FindingLevel.Unavailable) continue;
            if (before.Records != null && row.Records != null)
            {
                var old = before.Records.Select(r => r.Value);
                var next = row.Records.Select(r => r.Value);
                foreach (var value in next.Except(old)) changes.Add($"{row.Check} · Added {value}");
                foreach (var value in old.Except(next)) changes.Add($"{row.Check} · Removed {value}");
            }
            else if (before.Comparison != row.Comparison || row.Section == "Email" && before.Detail != row.Detail)
                changes.Add($"{row.Check} · Details changed");
        }
        foreach (var removed in previous.Where(p => current.All(c => c.Check != p.Check)))
            changes.Add($"{removed.Check} · No longer checked");
        return changes.ToArray();
    }

}

sealed class WebInspection
{
    readonly List<DomainFinding> rows = [];
    public DomainFinding[] Results => rows.ToArray();

    public void Certificate(X509Chain? chain, SslPolicyErrors errors)
    {
        if (chain == null || chain.ChainElements.Count == 0) return;
        var lines = chain.ChainElements.Cast<X509ChainElement>().Select(e =>
        {
            var cert = e.Certificate;
            return $"{cert.Subject}\nIssuer · {cert.Issuer}\n{cert.NotBefore:u} – {cert.NotAfter:u}\nSHA-256 · {cert.GetCertHashString(HashAlgorithmName.SHA256)}";
        });
        var detail = string.Join("\n\n", lines);
        if (errors != SslPolicyErrors.None) detail = $"Check trust and the hostname · {errors}\n" + detail;
        rows.Add(new("Certificate chain", errors == SslPolicyErrors.None ? "Valid" : "Invalid", detail)
            { Comparison = detail });
    }

    public void Headers(HttpResponseMessage response)
    {
        void Check(string name, Func<string, bool> valid, string advice)
        {
            var values = response.Headers.TryGetValues(name, out var entries) ? entries.ToArray() : [];
            string status = values.Length == 0 ? "Missing" : values.Length == 1 &&
                valid(values[0].Trim().ToLowerInvariant()) ? "Present" : "Review";
            rows.Add(new(name, status, status == "Present" ? "Basic check passed on this response only." : advice)
                { Comparison = string.Join("\n", values) });
        }
        Check("Strict-Transport-Security", v => v.Split(';').Any(d =>
        {
            var parts = d.Split('=', 2, StringSplitOptions.TrimEntries);
            return parts.Length == 2 && parts[0] == "max-age" && long.TryParse(parts[1].Trim('"'), out long age) && age > 0;
        }), "After confirming HTTPS works, set a positive HSTS max-age.");
        Check("X-Content-Type-Options", v => v == "nosniff", "Use nosniff and serve the correct content type.");
        Check("Referrer-Policy", v => v is "no-referrer" or "same-origin" or "strict-origin" or "strict-origin-when-cross-origin",
            "Consider strict-origin-when-cross-origin to limit disclosure across sites.");
        if (response.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml")
            Check("Content-Security-Policy", v => v.Split(';', StringSplitOptions.TrimEntries).Any(d =>
                    d.StartsWith("default-src ") || d.StartsWith("script-src ")),
                "Review script and default source restrictions for this HTML response.");
    }
}
