using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DnsClient;

namespace BuildFinch;

record SpfContext(string? Sender = null, IPAddress? Address = null, string? Helo = null)
{
    public static SpfContext? Parse(string sender, string address, string helo)
    {
        IPAddress? ip = null;
        if (address.Length > 0 && (!IPAddress.TryParse(address, out ip) || DomainInput.Host(address) == null)) return null;
        string? Domain(string name) => IPAddress.TryParse(name, out _) ? null : DomainInput.Host(name);
        var greeting = Domain(helo);
        if (helo.Length > 0 && greeting == null) return null;
        if (sender.Length == 0) return new(null, ip, greeting);
        var parts = sender.Split('@');
        if (parts.Length != 2 || parts[0].Length is 0 or > 64 || Domain(parts[1]) is not { } domain ||
            parts[0].Split('.').Any(s => s.Length == 0 || s.Any(c => !char.IsAsciiLetterOrDigit(c) &&
                !"!#$%&'*+-/=?^_~{|}\x60".Contains(c)))) return null;
        return new(parts[0] + "@" + domain, ip, greeting);
    }
}

sealed class SpfMacros(SpfContext context, Func<string, QueryType, Task<DomainAnswer>> lookup)
{
    // Only domain-spec macros occur in mechanisms. c, r and t belong to explanation text.
    static readonly Regex Macro = new(@"%(?:[%_-]|\{([slodipvh])([0-9]*)(r?)([.\-+,/_=]*)\})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    string[]? validated;

    async Task<string> ValidatedName(string domain, IPAddress ip)
    {
        if (validated == null)
        {
            var names = new List<string>();
            var ptr = await lookup(DomainInput.Reverse(ip), QueryType.PTR);
            foreach (var value in ptr.Values.Take(10))
            {
                var name = DomainInput.Host(value);
                if (name == null || IPAddress.TryParse(name, out _)) continue;
                var forward = await lookup(name, ip.GetAddressBytes().Length == 4 ? QueryType.A : QueryType.AAAA);
                if (forward.Values.Any(v => IPAddress.TryParse(v, out var a) && ip.Equals(a))) names.Add(name);
            }
            validated = names.ToArray();
        }
        return validated.FirstOrDefault(n => n == domain) ??
            validated.FirstOrDefault(n => n.EndsWith("." + domain, StringComparison.Ordinal)) ??
            validated.FirstOrDefault() ?? "unknown";
    }

    public async Task<string?> Expand(string spec, string domain)
    {
        if (spec.Length > 4096) throw new FormatException();
        var output = new StringBuilder();
        int offset = 0;
        foreach (Match m in Macro.Matches(spec))
        {
            string literal = spec[offset..m.Index];
            if (literal.Contains('%')) throw new FormatException();
            output.Append(literal);
            offset = m.Index + m.Length;
            if (m.Length == 2)
            {
                output.Append(m.Value[1] switch { '%' => "%", '_' => " ", _ => "%20" });
                continue;
            }
            var letter = m.Groups[1].Value[0];
            var ip = context.Address;
            string? value = char.ToLowerInvariant(letter) switch
            {
                's' => context.Sender,
                'l' => context.Sender?.Split('@')[0],
                'o' => context.Sender?.Split('@')[1],
                'd' => domain,
                'h' => context.Helo,
                'i' when ip != null => ip.GetAddressBytes().Length == 4 ? ip.ToString() :
                    string.Join(".", Convert.ToHexString(ip.GetAddressBytes()).ToLowerInvariant().ToCharArray()),
                'v' when ip != null => ip.GetAddressBytes().Length == 4 ? "in-addr" : "ip6",
                'p' when ip != null => await ValidatedName(domain, ip),
                _ => null
            };
            if (value == null) return null;
            string delimiters = m.Groups[4].Value;
            var parts = value.Split(delimiters.Length == 0 ? ['.'] : delimiters.ToCharArray());
            if (m.Groups[3].Length > 0) Array.Reverse(parts);
            int count = parts.Length;
            if (m.Groups[2].Length > 0 && (!int.TryParse(m.Groups[2].Value, out count) || count == 0))
                throw new FormatException();
            value = string.Join('.', parts.TakeLast(count));
            output.Append(char.IsUpper(letter) ? Uri.EscapeDataString(value) : value);
        }
        if (spec[offset..].Contains('%')) throw new FormatException();
        return output.Append(spec[offset..]).ToString();
    }
}
