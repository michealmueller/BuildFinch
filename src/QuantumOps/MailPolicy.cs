using System.Security.Cryptography;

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

    static Dictionary<string, string>? Tags(string record)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in record.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = part.IndexOf('=');
            if (separator <= 0 || !tags.TryAdd(part[..separator].Trim(), part[(separator + 1)..].Trim())) return null;
        }
        return tags;
    }

    // RFC 9989 §4.10: the exact domain and at most the seven rightmost ancestors.
    public static async Task<DomainFinding> Dmarc(string host, DnsState existence,
        Func<string, Task<DomainAnswer>> txt)
    {
        var labels = host.Split('.');
        string? source = null;
        Dictionary<string, string>? policy = null;
        bool multiple = false;
        for (int i = 0; i < labels.Length; i = Math.Max(i + 1, labels.Length - 7))
        {
            string domain = string.Join('.', labels[i..]);
            var answer = await txt("_dmarc." + domain);
            if (answer.Failed) return Unknown("DMARC");
            var records = answer.Values.Where(s => s.Split(';')[0].Trim() == "v=DMARC1").ToArray();
            if (records.Length == 0) continue;
            if (records.Length > 1) { multiple = true; continue; }
            var tags = Tags(records[0]);
            if (tags == null) return new("DMARC", "Review policy", $"Check duplicate or malformed tags at {domain}.");
            string? psd = tags.GetValueOrDefault("psd");
            if (psd == "y" && source != null) break;
            source = domain;
            policy = tags;
            if (i == 0 || psd is "n" or "y") break;
        }
        if (policy == null) return multiple
            ? new("DMARC", "Review policy", "Multiple DMARC records at one name. Publish a single policy.")
            : new("DMARC", "Missing", "No policy was found at this name or its parents.");
        bool inherited = host != source;
        bool valid = policy.ContainsKey("p") && new[] { "p", "sp", "np" }.All(k =>
            !policy.TryGetValue(k, out var v) || v is "none" or "quarantine" or "reject");
        if (!valid)
        {
            bool reports = policy.GetValueOrDefault("rua", "").Split(',').Any(v =>
                Uri.TryCreate(v.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == "mailto" && uri.Host.Length > 0);
            return new("DMARC", reports ? "Monitor" : "Review policy",
                $"Invalid policy at {source}. Correct the p, sp and np tags." + (reports ? " Reporting fallback applies." : ""));
        }
        if (inherited && existence is DnsState.Restricted or DnsState.Unavailable &&
            (policy.ContainsKey("sp") || policy.ContainsKey("np"))) return Unknown("DMARC");
        string tag = inherited ? (existence == DnsState.Nonexistent ? "np" : "sp") : "p";
        if (!policy.ContainsKey(tag)) tag = "p";
        var detail = $"{(inherited ? "Inherited from" : "Published at")} {source} · {tag}={policy[tag]}. " +
            (multiple ? "Remove duplicate records at the skipped name. " : "");
        return policy[tag] switch
        {
            "none" => new("DMARC", "Monitor", detail + "Review alignment reports before enforcing."),
            "quarantine" => new("DMARC", "Quarantine", detail + "Receivers are asked to treat failures as suspicious."),
            _ => new("DMARC", "Reject", detail + "Receivers are asked to reject failures.")
        };
    }

    public static DomainFinding Dkim(DomainAnswer? answer)
    {
        if (answer == null) return new("DKIM", "Unchecked", "Enter the selector from the signature’s s= field.");
        if (answer.Failed) return Unknown("DKIM");
        if (answer.Records.Length == 0) return new("DKIM", "Missing", "Verify the selector and signing domain.");
        if (answer.Records.Length > 1) return new("DKIM", "Ambiguous", "Publish one record for this selector.");
        var tags = Tags(answer.Records[0].Value);
        var invalid = new DomainFinding("DKIM", "Invalid", "Check the DKIM version, key type, tags and public key encoding.");
        if (tags == null || !tags.TryGetValue("p", out var key) ||
            tags.TryGetValue("v", out var version) && (version != "DKIM1" || tags.Keys.First() != "v")) return invalid;
        if (key.Length == 0) return new("DKIM", "Revoked", "The key is empty. Check your signing provider’s active selector.");
        if (tags.TryGetValue("h", out var hashes) && !hashes.Split(':', StringSplitOptions.TrimEntries).Contains("sha256") ||
            tags.TryGetValue("s", out var services) && !services.Split(':', StringSplitOptions.TrimEntries).Any(s => s is "*" or "email"))
            return new("DKIM", "Incompatible", "Check that the key allows email and SHA-256.");
        try
        {
            byte[] data = Convert.FromBase64String(key);
            string kind = tags.GetValueOrDefault("k", "rsa");
            if (kind == "ed25519")
                return data.Length == 32 ? new("DKIM", "Published", "Ed25519 · 32-byte public key format.") : invalid;
            if (kind != "rsa") return new("DKIM", "Unsupported", "Expected an RSA or Ed25519 key.");
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(data, out int consumed);
            if (consumed != data.Length) return invalid;
            return rsa.KeySize switch
            {
                < 1024 => new("DKIM", "Invalid", $"RSA · {rsa.KeySize} bits. Replace this key before signing."),
                < 2048 => new("DKIM", "Review size", $"RSA · {rsa.KeySize} bits. Plan a rotation to at least 2048 bits."),
                _ => new("DKIM", "Published", $"RSA · {rsa.KeySize} bits. Public key structure verified.")
            };
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException) { return invalid; }
    }
}
