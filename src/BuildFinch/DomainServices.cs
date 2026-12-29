using System.Net;
using System.Text.Json;

namespace BuildFinch;

record DomainOptions(bool Dnssec = false, bool Registration = false, bool Policy = false);

sealed class DomainServices(HttpClient client)
{
    public static readonly DomainServices Default = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }) { MaxResponseContentBufferSize = 1024 * 1024, Timeout = TimeSpan.FromSeconds(7) });

    async Task<DomainFinding> Inspect(string check, CancellationToken stop, Func<CancellationToken, Task<DomainFinding>> run)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await run(limit.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return new(check, "Unavailable", "No usable response. Check connectivity and retry.");
        }
    }

    public Task<DomainFinding> Dnssec(string host, CancellationToken stop) => Inspect("DNSSEC", stop, async token =>
    {
        var url = $"https://dns.google/resolve?name={host}&type=A&do=1&cd=0&edns_client_subnet=0.0.0.0/0";
        using var doc = JsonDocument.Parse(await client.GetByteArrayAsync(url, token));
        var root = doc.RootElement;
        var question = root.GetProperty("Question")[0];
        if (question.GetProperty("name").GetString()?.TrimEnd('.') != host || question.GetProperty("type").GetInt32() != 1 ||
            root.GetProperty("TC").GetBoolean() || root.GetProperty("CD").GetBoolean() || root.GetProperty("Status").GetInt32() != 0)
            return new("DNSSEC", "Unavailable", "Google Public DNS could not provide a complete successful A lookup.");
        return root.GetProperty("AD").GetBoolean()
            ? new("DNSSEC", "Validated", "Google Public DNS authenticated the A response, which may include a proof of absence.")
            : new("DNSSEC", "Unconfirmed", "Google Public DNS did not authenticate this response. The zone or a target may be unsigned.");
    });

    public Task<DomainFinding> Policy(string host, DomainAnswer mx, CancellationToken stop) =>
        Inspect("MTA-STS policy", stop, async token =>
        {
            using var response = await client.GetAsync($"https://mta-sts.{host}/.well-known/mta-sts.txt", token);
            if (response.StatusCode != HttpStatusCode.OK) return new("MTA-STS policy", "Unavailable", "Expected HTTPS 200 at the policy URL.");
            var text = await response.Content.ReadAsStringAsync(token);
            if (text.Length > 65536) return new("MTA-STS policy", "Unavailable", "Policy exceeds the inspection limit.");
            return AdvancedMail.Policy(text, mx);
        });

    public Task<DomainFinding> Registration(string host, CancellationToken stop) =>
        Inspect("Registration", stop, async token =>
        {
            using var bootstrap = JsonDocument.Parse(await client.GetByteArrayAsync("https://data.iana.org/rdap/dns.json", token));
            string tld = host.Split('.')[^1];
            var endpoint = bootstrap.RootElement.GetProperty("services").EnumerateArray()
                .Where(s => s.GetArrayLength() == 2 && s[0].EnumerateArray().Any(t => t.GetString() == tld))
                .SelectMany(s => s[1].EnumerateArray()).Select(e => e.GetString())
                .FirstOrDefault(s => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https" &&
                    u.IsDefaultPort && u.HostNameType == UriHostNameType.Dns && !u.IsLoopback &&
                    u.UserInfo == "" && u.Query == "" && u.Fragment == "");
            if (endpoint == null) return new("Registration", "Unavailable", "No HTTPS RDAP service found in the IANA directory.");
            using var response = await client.GetAsync(endpoint.TrimEnd('/') + "/domain/" + host, token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new("Registration", "Unavailable", "No registry match. Try the registered domain instead of a subdomain.");
            response.EnsureSuccessStatusCode();
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            var domain = data.RootElement;
            if (!string.Equals(domain.GetProperty("ldhName").GetString(), host, StringComparison.OrdinalIgnoreCase))
                return new("Registration", "Unavailable", "Registry name did not match.");
            if (domain.TryGetProperty("events", out var events))
                foreach (var item in events.EnumerateArray())
                    if (item.GetProperty("eventAction").GetString() == "expiration" &&
                        item.GetProperty("eventDate").TryGetDateTimeOffset(out var expiry))
                    {
                        var remaining = expiry - DateTimeOffset.UtcNow;
                        return new DomainFinding("Registration", remaining <= TimeSpan.Zero ? "Date passed" :
                            remaining.TotalDays <= 30 ? "Expires soon" : "Current",
                            $"Registry expiration {expiry:u}. Confirm renewal with the registrar.") { Comparison = expiry.ToString("O") };
                    }
            return new("Registration", "Unavailable", "The registry did not supply an expiration date.");
        });
}
