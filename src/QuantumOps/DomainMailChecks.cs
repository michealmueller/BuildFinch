namespace QuantumOps;

static class AdvancedMail
{
    static Dictionary<string, string>? Tags(string record, char separator)
    {
        var result = new Dictionary<string, string>();
        foreach (var item in record.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = item.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || pair[0].Length == 0 || !result.TryAdd(pair[0], pair[1])) return null;
        }
        return result;
    }

    static bool Https(string value) => Uri.TryCreate(value, UriKind.Absolute, out var url) &&
        url.Scheme == "https" && url.UserInfo.Length == 0 && url.Fragment.Length == 0;

    static bool ReportAddress(string value) => Https(value) ||
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == "mailto" &&
        url.UserInfo.Length > 0 && url.Host.Length > 0 && url.Query.Length == 0 && url.Fragment.Length == 0;

    public static DomainFinding Record(string check, string version, DomainAnswer answer)
    {
        if (answer.Failed) return new(check, "Unavailable", "Retry when DNS is available.");
        var policies = answer.Values.Where(v => v.Split(';')[0].Trim() == "v=" + version).ToArray();
        if (policies.Length == 0) return new(check, "Not configured", "No matching optional record at this domain.");
        if (policies.Length > 1) return new(check, "Duplicate", "Publish one record for this version.");
        var tags = Tags(policies[0], ';');
        var invalid = new DomainFinding(check, "Invalid", $"Check the {version} tag names, format and required values.");
        if (tags == null) return invalid;
        DomainFinding Published(string detail) => new(check, "Published", detail) { Comparison = policies[0] };
        switch (version)
        {
            case "BIMI1":
                if (!tags.TryGetValue("l", out var logo)) return invalid;
                if (logo.Length == 0) return new(check, "Declined", "An empty logo location opts out of logo display.");
                if (!Https(logo) || tags.TryGetValue("a", out var cert) && cert.Length > 0 && !Https(cert)) return invalid;
                return Published("Default selector has an HTTPS logo location. Logo and evidence files were not downloaded.");
            case "TLSRPTv1":
                if (!tags.TryGetValue("rua", out var rua)) return invalid;
                var targets = rua.Split(',', StringSplitOptions.TrimEntries);
                return targets.All(ReportAddress) ? Published($"{targets.Length} reporting destinations. No reports sent.") : invalid;
            case "STSv1":
                return tags.TryGetValue("id", out var id) && id.Length is >= 1 and <= 32 && id.All(char.IsAsciiLetterOrDigit)
                    ? Published("Valid policy identifier. The optional HTTPS check inspects delivery rules.") : invalid;
            default: return invalid;
        }
    }

    public static DomainFinding Policy(string text, DomainAnswer mx)
    {
        var fields = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Split(':', 2, StringSplitOptions.TrimEntries)).ToArray();
        var invalid = new DomainFinding("MTA-STS policy", "Invalid", "Check version, mode, max_age and MX patterns in the HTTPS policy.");
        if (fields.Length == 0 || fields.Any(f => f.Length != 2) || fields[0][0] != "version") return invalid;
        string? Single(string field) => fields.Where(f => f[0] == field).Select(f => f[1]).ToArray() is [var value] ? value : null;
        var mode = Single("mode");
        var age = Single("max_age");
        if (Single("version") != "STSv1" || mode is not ("enforce" or "testing" or "none") ||
            age is not { Length: >= 1 and <= 10 } || !age.All(char.IsAsciiDigit)) return invalid;
        var patterns = fields.Where(f => f[0] == "mx").Select(f => f[1].ToLowerInvariant()).ToArray();
        if (mode != "none" && patterns.Length == 0 || patterns.Any(p =>
            System.Net.IPAddress.TryParse(p.TrimStart('*', '.'), out _) ||
            DomainInput.Host(p.StartsWith("*.") ? p[2..] : p) == null || p.Contains('*') && !p.StartsWith("*."))) return invalid;
        bool Matches(string target) => patterns.Any(p => p == target || p.StartsWith("*.") &&
            target.IndexOf('.') is > 0 and var dot && target[dot..] == p[1..]);
        string summary = $"Mode {mode} · cache {age}s · {patterns.Length} MX patterns.";
        var hosts = mx.Values.Select(v => v.Split(' ').Last().TrimEnd('.').ToLowerInvariant()).ToArray();
        if (mode != "none" && (mx.Failed || hosts.Length == 0))
            return new("MTA-STS policy", "Unavailable", summary + " Could not compare MX hosts.");
        if (mode != "none" && !hosts.All(Matches))
            return new("MTA-STS policy", "Mismatch", summary + " Compare the policy patterns with the published MX hosts.");
        return new("MTA-STS policy", mode == "enforce" ? "Enforcing" : mode == "testing" ? "Testing" : "Disabled",
            summary) { Comparison = text };
    }
}
