using System.Globalization;
using System.Net;
using DnsClient;
using DnsClient.Protocol;

namespace BuildFinch;

enum Resolver { Device, Cloudflare, Google }
enum DnsState { Found, Missing, Nonexistent, Restricted, Unavailable }
record DomainRecord(string Value, int Ttl);
record DomainAnswer(DnsState State, params DomainRecord[] Records)
{
    public IEnumerable<string> Values => Records.Select(r => r.Value);
    public bool Failed => State is DnsState.Restricted or DnsState.Unavailable;
}

delegate Task<DomainAnswer> DomainQuery(string name, QueryType type, Resolver resolver, CancellationToken stop);

sealed class DomainDns
{
    // Use distinct caches so one resolver's answers cannot satisfy a comparison with another.
    readonly Dictionary<Resolver, LookupClient> clients = new();
    readonly SemaphoreSlim slots = new(4);

    LookupClient Client(Resolver resolver)
    {
        lock (clients)
        {
            if (clients.TryGetValue(resolver, out var existing)) return existing;
            NameServer[] servers = resolver switch
            {
                Resolver.Cloudflare => [new(IPAddress.Parse("1.1.1.1"))],
                Resolver.Google => [new(IPAddress.Parse("8.8.8.8"))],
                _ => NameServer.ResolveNameServers(true, fallbackToGooglePublicDns: false).Take(2).ToArray()
            };
            if (servers.Length == 0) throw new InvalidOperationException();
            return clients[resolver] = new LookupClient(new LookupClientOptions(servers)
            {
                AutoResolveNameServers = false, UseCache = true, Retries = 0,
                UseRandomNameServer = false, ThrowDnsErrors = false, Timeout = TimeSpan.FromSeconds(3)
            });
        }
    }

    public async Task<DomainAnswer> Query(string name, QueryType type, Resolver resolver, CancellationToken stop)
    {
        await slots.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(6));
            var response = await Client(resolver).QueryAsync(name.TrimEnd('.') + ".", type,
                cancellationToken: limit.Token).ConfigureAwait(false);
            if (response.Header.ResponseCode == DnsHeaderResponseCode.Refused) return new(DnsState.Restricted);
            if (response.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain)
                return new(response.Answers.Count == 0 ? DnsState.Nonexistent : DnsState.Unavailable);
            if (response.HasError || response.Header.ResultTruncated) return new(DnsState.Unavailable);
            var records = response.Answers.Where(a => (int)a.RecordType == (int)type)
                .Select(a => new DomainRecord(a switch
                {
                    TxtRecord txt => string.Concat(txt.Text),
                    MxRecord mx => $"{mx.Preference} {mx.Exchange}",
                    ARecord ip => ip.Address.ToString(),
                    AaaaRecord ip => ip.Address.ToString(),
                    CNameRecord alias => alias.CanonicalName.Value,
                    NsRecord ns => ns.NSDName.Value,
                    PtrRecord ptr => ptr.PtrDomainName.Value,
                    SoaRecord s => $"{s.MName} {s.RName} {s.Serial} {s.Refresh} {s.Retry} {s.Expire} {s.Minimum}",
                    _ => throw new InvalidOperationException()
                }, a.TimeToLive)).ToArray();
            return new(records.Length == 0 ? DnsState.Missing : DnsState.Found, records);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception) { return new(DnsState.Unavailable); }
        finally { slots.Release(); }
    }
}

static class DomainInput
{
    static bool Label(string value) => value.Length is >= 1 and <= 63 &&
        !value.StartsWith('-') && !value.EndsWith('-') && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public static string? Host(string input)
    {
        var text = input.Trim();
        if (IPAddress.TryParse(text, out var address))
            return !text.Contains('%') && !text.Contains('[') &&
                (text.Contains(':') || address.ToString() == text) ? address.ToString() : null;
        try
        {
            var host = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(text).ToLowerInvariant();
            if (host.EndsWith('.')) host = host[..^1];
            if (host.Length > 253 || !host.Contains('.') || IPAddress.TryParse(host, out _) ||
                !host.Split('.').All(Label))
                return null;
            return host;
        }
        catch (ArgumentException) { return null; }
    }

    public static bool Selector(string host, string selector) =>
        selector.Length == 0 || (!IPAddress.TryParse(host, out _) && selector.Split('.').All(Label) &&
            $"{selector}._domainkey.{host}".Length <= 253);

    public static string Reverse(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 ? string.Join(".", bytes.Reverse()) + ".in-addr.arpa"
            : string.Join(".", Convert.ToHexString(bytes).Reverse()) + ".ip6.arpa";
    }

    public static bool PublicV4(string text)
    {
        if (!IPAddress.TryParse(text, out var ip) || ip.ToString() != text ||
            ip.GetAddressBytes() is not [var a, var b, var c, _]) return false;
        return (a, b, c) is not ((0 or 10 or 127 or >= 224, _, _) or
            (100, >= 64 and <= 127, _) or (169, 254, _) or (172, >= 16 and <= 31, _) or
            (192, 0, 0 or 2) or (192, 88, 99) or (192, 168, _) or
            (198, 18 or 19, _) or (198, 51, 100) or (203, 0, 113));
    }
}
