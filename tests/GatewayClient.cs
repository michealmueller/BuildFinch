using System.Net.Http.Json;

namespace QuantumOps;

record Project(string Id);
record Catalog(Project[] Projects);

// Exercise the original Docker service independently of the standalone client.
sealed class GatewayClient(HttpClient http) : BuildsClient
{
    public override async Task<string> ProjectPath(CancellationToken ct)
    {
        var catalog = await http.GetFromJsonAsync<Catalog>("projects", ct);
        var id = catalog?.Projects.FirstOrDefault()?.Id ?? throw new InvalidDataException();
        return $"projects/{Uri.EscapeDataString(id)}/builds";
    }

    public override async Task<Page> List(string path, int offset, CancellationToken ct) =>
        await http.GetFromJsonAsync<Page>($"{path}?offset={offset}&limit=20", ct) ?? throw new InvalidDataException();

    public override async Task<Build?> Favorite(string path, string id, CancellationToken ct)
    {
        if (!Guid.TryParseExact(id, "D", out _)) return null;
        try
        {
            var build = await http.GetFromJsonAsync<Build>($"{path}/{id}", ct);
            return build?.Id == id ? build : null;
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    protected override Task<HttpResponseMessage> OpenArchive(string path, Build build, CancellationToken ct) =>
        http.GetAsync($"{path}/{Uri.EscapeDataString(build.Id)}/download", HttpCompletionOption.ResponseHeadersRead, ct);

    record Receipt(string Sha256);
    protected override async Task<bool> CheckReceipt(HttpResponseMessage response, string path, Build build,
        string expected, CancellationToken ct)
    {
        var endpoint = $"{path}/{Uri.EscapeDataString(build.Id)}";
        bool serverChecked = response.Headers.TryGetValues("X-QuantumOps-Receipt", out var values);
        if (serverChecked)
        {
            if (!Guid.TryParse(values!.FirstOrDefault(), out var receiptId))
                throw new InvalidDataException("Invalid download receipt.");
            var receipt = await http.GetFromJsonAsync<Receipt>($"{endpoint}/checksums/{receiptId}", ct).ConfigureAwait(false);
            if (!string.Equals(receipt?.Sha256, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("API checksum mismatch.");
        }
        return serverChecked;
    }

    public override void Dispose() => http.Dispose();
}
