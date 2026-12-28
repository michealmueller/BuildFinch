using System.Net;
using System.Text.RegularExpressions;

namespace QuantumOps;

static class MailPolicy
{
    static DomainFinding Unknown(string check) =>
        new(check, "Unavailable", "DNS lookup failed. Retry before changing the configuration.");

    public static DomainFinding Mx(DomainAnswer answer)
    {
        if (answer.Failed || answer.State == DnsState.Nonexistent) return Unknown("Mail exchange");
        if (answer.State == DnsState.Missing)
            return new("Mail exchange", "Absent", "Senders may fall back to the domain’s A or AAAA records. Verify the intended route.");
        if (answer.Values.Any(v => v.EndsWith(" .")))
            return answer.Values.SequenceEqual(["0 ."])
                ? new("Mail exchange", "Null MX", "This domain explicitly declines inbound mail.")
                : new("Mail exchange", "Invalid", "Publish a single null MX with preference zero or remove the null entry.");
        return new("Mail exchange", "Published", "Lower preference numbers are tried first. Verify the preferred host in the MX records.");
    }

    static bool Address(string value, int bits)
    {
        var parts = value.Split('/');
        return parts.Length <= 2 && IPAddress.TryParse(parts[0], out var ip) &&
            ip.GetAddressBytes().Length * 8 == bits && (bits != 32 || ip.ToString() == parts[0]) &&
            (parts.Length == 1 || parts[1].All(char.IsAsciiDigit) && int.TryParse(parts[1], out int prefix) && prefix <= bits);
    }

    public static DomainFinding Spf(DomainAnswer answer)
    {
        if (answer.Failed) return Unknown("SPF");
        var policies = answer.Values.Where(s => s.Equals("v=spf1", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("v=spf1 ", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (policies.Length == 0) return new("SPF", "Missing", "Check whether this domain should authorize mail senders.");
        if (policies.Length > 1) return new("SPF", "Duplicate", "Combine sender rules into one SPF policy.");
        var invalid = new DomainFinding("SPF", "Review syntax", "Check mechanism names, domains, IP prefixes and modifiers.");
        var lookups = 0;
        bool redirect = false, all = false;
        foreach (var raw in policies[0].ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var term = "+-~?".Contains(raw[0]) ? raw[1..] : raw;
            if (term == "all") { all = true; continue; }
            if (term.StartsWith("ip4:") || term.StartsWith("ip6:"))
            {
                if (!Address(term[4..], term[2] == '4' ? 32 : 128)) return invalid;
                continue;
            }
            if (term.Contains('%')) return new("SPF", "Review macros", "Expand macros for a specific sender before evaluating this policy.");
            if (term.StartsWith("redirect="))
            {
                if (redirect || raw != term || DomainInput.Host(term[9..]) == null) return invalid;
                redirect = true;
            }
            else if (Regex.IsMatch(raw, @"^[a-z][a-z0-9._-]*=\S+$", RegexOptions.NonBacktracking)) continue;
            else if (term.StartsWith("include:") || term.StartsWith("exists:") || term.StartsWith("ptr:"))
            {
                if (DomainInput.Host(term[(term.IndexOf(':') + 1)..]) == null) return invalid;
            }
            else if (term != "ptr")
            {
                var match = Regex.Match(term, @"^(?:a|mx)(?::([^/]+))?(?:/([0-9]{1,2}))?(?://([0-9]{1,3}))?$",
                    RegexOptions.NonBacktracking);
                if (!match.Success || match.Groups[1].Success && DomainInput.Host(match.Groups[1].Value) == null ||
                    match.Groups[2].Success && int.Parse(match.Groups[2].Value) > 32 ||
                    match.Groups[3].Success && int.Parse(match.Groups[3].Value) > 128) return invalid;
            }
            lookups++;
        }
        if (all && redirect) lookups--;
        return new("SPF", lookups > 10 ? "Lookup risk" : "Published",
            $"{lookups} top-level DNS terms. Check nested policies too. Evaluating more than 10 lookup terms exceeds the SPF limit.");
    }

    static string[] Tags(string record, string key) => record.Split(';').Select(t => t.Split('=', 2))
        .Where(p => p.Length == 2 && p[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
        .Select(p => p[1].Trim()).ToArray();

    public static DomainFinding Dmarc(DomainAnswer answer)
    {
        if (answer.Failed) return Unknown("DMARC");
        var policies = answer.Values.Where(s => s.Split(';')[0].Trim() == "v=DMARC1").ToArray();
        if (policies.Length == 0) return new("DMARC", "Missing here", "Check the parent domain for an inherited policy.");
        return (policies.Length == 1 ? Tags(policies[0], "p") : []) switch
        {
            ["none"] => new("DMARC", "Monitor", "No enforcement requested. Review alignment reports before enforcing."),
            ["quarantine"] => new("DMARC", "Quarantine", "Receivers are asked to treat failures as suspicious."),
            ["reject"] => new("DMARC", "Reject", "Receivers are asked to reject failures."),
            _ => new("DMARC", "Review policy", "Publish one DMARC record with a single valid p tag.")
        };
    }

    public static DomainFinding Dkim(DomainAnswer? answer)
    {
        if (answer == null) return new("DKIM", "Unchecked", "Enter the selector from the signature’s s= field.");
        if (answer.Failed) return Unknown("DKIM");
        var keys = answer.Values.SelectMany(s => Tags(s, "p")).ToArray();
        return keys switch
        {
            [] => new("DKIM", "Missing", "Verify the selector and signing domain."),
            [""] => new("DKIM", "Revoked", "The key is empty. Check your signing provider’s active selector."),
            [_] => new("DKIM", "Published", "A key tag exists. Verify signing against an actual message."),
            _ => new("DKIM", "Ambiguous", "Check for duplicate selector keys.")
        };
    }
}
