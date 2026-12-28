using System.Net;
using System.Text.RegularExpressions;
using DnsClient;

namespace QuantumOps;

// Inspect possible DNS work, not a pass/fail decision for a message. Cached includes
// still count each time they occur on a path. Only the current path detects cycles.
sealed class SpfAnalysis(SpfContext context, Func<string, QueryType, Task<DomainAnswer>> lookup)
{
    readonly SpfMacros macros = new(context, lookup);
    readonly HashSet<string> path = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> trace = [];
    int terms;
    int missingInputs;

    static readonly Regex Mechanism = new(
        @"^(a|mx|ptr|exists|include)(?::((?:%\{[^}]*\}|[^/{}])+))?(?:/([0-9]{1,2}))?(?://([0-9]{1,3}))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static bool Address(string value, int bits)
    {
        var parts = value.Split('/');
        return parts.Length <= 2 && !parts[0].Contains('%') && IPAddress.TryParse(parts[0], out var ip) &&
            ip.GetAddressBytes().Length * 8 == bits && (bits != 32 || ip.ToString() == parts[0]) &&
            (parts.Length == 1 || parts[1].All(char.IsAsciiDigit) && int.TryParse(parts[1], out int prefix) && prefix <= bits);
    }

    static string DnsName(string expanded)
    {
        // SPF owners commonly contain underscores. Never pass escapes or separators to the DNS client.
        var name = expanded.EndsWith('.') ? expanded[..^1] : expanded;
        while (name.Length > 253 && name.IndexOf('.') is > 0 and var split) name = name[(split + 1)..];
        if (name.Length > 253 || !name.Contains('.') || name.Split('.').Any(l => l.Length is 0 or > 63) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && !".-_+@%=".Contains(c))) throw new FormatException();
        return name.ToLowerInvariant();
    }

    public async Task<DomainFinding> Inspect(string domain, DomainAnswer root)
    {
        DomainFinding? error;
        try { error = await Walk(domain, root); }
        catch (FormatException) { error = new("SPF", "Review syntax", "Check mechanisms, macros, domains and IP prefixes."); }
        var finding = error ?? (missingInputs > 0
            ? new DomainFinding("SPF", "Needs inputs", "Supply the envelope sender, sending IP or HELO to resolve remaining macros.")
            : new DomainFinding("SPF", "Published", "The count includes nested policies. A matching mechanism may stop evaluation earlier."));
        return finding with { Detail = $"{terms} DNS terms examined · limit 10. {finding.Detail}" +
            (trace.Count > 0 ? "\n" + string.Join("\n", trace) : "") };
    }

    async Task<DomainFinding?> Walk(string domain, DomainAnswer answer)
    {
        if (!path.Add(domain)) return new("SPF", "Cycle", "Remove the circular include or redirect.");
        try
        {
            if (answer.Failed) return new("SPF", "Unavailable", "A policy lookup failed. Retry before changing DNS.");
            var records = answer.Values.Where(s => s.Equals("v=spf1", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("v=spf1 ", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (records.Length == 0) return new("SPF", path.Count == 1 ? "Missing" : "Missing policy",
                $"No SPF policy at {domain}. Check the sender configuration.");
            if (records.Length > 1) return new("SPF", "Duplicate", $"Combine SPF records at {domain}.");
            string? redirect = null;
            bool all = false;
            foreach (var raw in records[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                if (raw.StartsWith("redirect=", StringComparison.OrdinalIgnoreCase))
                {
                    if (redirect != null || raw.Length == 9) throw new FormatException();
                    redirect = raw[9..];
                    continue;
                }
                if (Regex.IsMatch(raw, @"^[a-zA-Z][a-zA-Z0-9._-]*=\S+$", RegexOptions.NonBacktracking)) continue;
                if (all) continue;
                var term = "+-~?".Contains(raw[0]) ? raw[1..] : raw;
                if (term.Equals("all", StringComparison.OrdinalIgnoreCase)) { all = true; continue; }
                if (term.StartsWith("ip4:", StringComparison.OrdinalIgnoreCase) ||
                    term.StartsWith("ip6:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Address(term[4..], term[2] == '4' ? 32 : 128)) throw new FormatException();
                    continue;
                }
                var match = Mechanism.Match(term);
                if (!match.Success) throw new FormatException();
                var kind = match.Groups[1].Value.ToLowerInvariant();
                var arg = match.Groups[2].Value;
                if (arg.Length == 0 && kind is "include" or "exists" ||
                    kind is not ("mx" or "a") && (match.Groups[3].Success || match.Groups[4].Success) ||
                    match.Groups[3].Success && int.Parse(match.Groups[3].Value) > 32 ||
                    match.Groups[4].Success && int.Parse(match.Groups[4].Value) > 128) throw new FormatException();
                if (await Visit(domain, kind, arg) is { } issue) return issue;
            }
            return all || redirect == null ? null : await Visit(domain, "redirect", redirect);
        }
        finally { path.Remove(domain); }
    }

    async Task<DomainFinding?> Visit(string domain, string kind, string spec)
    {
        if (++terms > 10) return new("SPF", "Lookup risk", "A possible path exceeds the limit. Simplify includes or redirects.");
        if (spec.Length == 0) return null;
        string? expanded = await macros.Expand(spec, domain);
        if (expanded == null) { missingInputs++; return null; }
        var name = DnsName(expanded);
        if (spec.Contains('%') || kind is "include" or "redirect") trace.Add($"{kind} → {name}");
        if (kind is not ("include" or "redirect")) return null;
        return await Walk(name, await lookup(name, QueryType.TXT));
    }
}
