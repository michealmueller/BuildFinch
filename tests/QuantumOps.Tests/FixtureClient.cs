namespace QuantumOps.Tests;

// Desktop fixtures exercise the same client boundary as the live Expo implementation.
sealed class FixtureClient(Func<int, Page>? page = null, Func<Build, HttpResponseMessage>? archive = null,
    Func<string, Build?>? favorite = null, Func<CancellationToken, Task<Page>>? load = null) : BuildsClient
{
    public override Task<string> ProjectPath(CancellationToken ct) => Task.FromResult("projects/test/builds");

    public override Task<Page> List(string path, int offset, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (load != null) return load(ct);
        return Task.FromResult(page?.Invoke(offset) ?? throw new InvalidOperationException("Unexpected list request"));
    }

    public override Task<Build?> Favorite(string path, string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(favorite?.Invoke(id));
    }

    protected override Task<HttpResponseMessage> OpenArchive(string path, Build build, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(archive?.Invoke(build) ?? throw new InvalidOperationException("Unexpected archive request"));
    }

    public override void Dispose() { }
}

sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => Task.FromResult(respond(request));
}
