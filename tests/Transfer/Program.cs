using System.Net;
using System.Net.Sockets;
using System.Text;
using QuantumOps;

// Explicit opt-in only. Use a known checksum independent of the download.
if (args is ["--live", var projectId, var buildId, var expected])
{
    if (!Guid.TryParseExact(projectId, "D", out _) || !Guid.TryParse(buildId, out _) || expected.Length != 64 || !expected.All(Uri.IsHexDigit))
        throw new ArgumentException("Supply a project UUID, a build UUID and a SHA-256 hex digest.");
    using var live = new ExpoClient();
    await live.Connect(Environment.GetEnvironmentVariable("EXPO_TOKEN") ?? throw new Exception("Supply EXPO_TOKEN for this test."), default, projectId);
    var project = await live.ProjectPath(default);
    var build = await live.Favorite(project, buildId, default);
    if (build?.FileType == null) throw new Exception("Selected archive is unavailable.");
    var scratch = Directory.CreateTempSubdirectory();
    var target = Path.Combine(scratch.FullName, build.FileName);
    try
    {
        var result = await live.Download(project, build, target, new Progress<TransferProgress>(), default);
        if (!result.Sha256.Equals(expected, StringComparison.OrdinalIgnoreCase)
            || await BuildsClient.HashFile(target, default) != result.Sha256)
            throw new Exception("The downloaded file and supplied checksum must match.");
        Console.WriteLine($"Passed live build {build.Id} ({result.Bytes} bytes). SHA-256 {result.Sha256}");
    }
    finally
    {
        File.Delete(target);
        scratch.Delete();
    }
    return;
}

if (args.Length != 0) throw new ArgumentException("Expected --live PROJECT_ID BUILD_ID SHA256.");

// One real loopback HTTP response per transfer. No credentials, persistent service or external network.
var bytes = new byte[400_000];
Random.Shared.NextBytes(bytes);
var dir = Directory.CreateTempSubdirectory();
var destination = Path.Combine(dir.FullName, "build.apk");
var sample = new Build("test", "ANDROID", "FINISHED", "preview", "1", "1", DateTimeOffset.UtcNow, false, "apk", null);
try
{
    foreach (string mode in new[] { "success", "missing", "cancel" })
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new LoopbackClient(new Uri($"http://{listener.LocalEndpoint}/"));
        var response = SendResponse(listener, mode, bytes, dir, cancel, timeout.Token);
        try
        {
            var result = await client.Download("test", sample, destination, new Progress<TransferProgress>(), cancel.Token);
            if (mode != "success" || result.Sha256 != await BuildsClient.HashFile(destination, timeout.Token))
                throw new Exception("Unexpected transfer result");
        }
        catch (OperationCanceledException) when (mode == "cancel" && !timeout.IsCancellationRequested) { }
        catch (HttpRequestException ex) when (mode == "missing" && ex.StatusCode == HttpStatusCode.Gone) { }
        await response;
        if (!File.ReadAllBytes(destination).SequenceEqual(bytes) || dir.GetFiles().Length != 1)
            throw new Exception("Download changed existing data or left a temporary file.");
        Console.WriteLine($"Passed {mode}");
    }
}
finally { dir.Delete(true); }

static async Task SendResponse(TcpListener listener, string mode, byte[] bytes,
    DirectoryInfo dir, CancellationTokenSource cancel, CancellationToken ct)
{
    using var peer = await listener.AcceptTcpClientAsync(ct);
    await using var stream = peer.GetStream();
    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
    while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
    var missing = mode == "missing";
    string status = missing ? "410 Gone" : "200 OK";
    var header = $"HTTP/1.1 {status}\r\nContent-Length: {(missing ? 0 : bytes.Length)}\r\nConnection: close\r\n\r\n";
    await stream.WriteAsync(Encoding.ASCII.GetBytes(header), ct);
    if (missing) return;
    await stream.WriteAsync(bytes.AsMemory(0, 1024), ct);
    if (mode == "cancel")
    {
        // Keep the body incomplete until the client has started writing the temporary file.
        while (!dir.EnumerateFiles("*.part").Any()) await Task.Delay(10, ct);
        cancel.Cancel();
    }
    else await stream.WriteAsync(bytes.AsMemory(1024), ct);
}

sealed class LoopbackClient(Uri url) : BuildsClient
{
    readonly HttpClient http = new(new HttpClientHandler { UseProxy = false });
    protected override Task<HttpResponseMessage> OpenArchive(string path, Build build, CancellationToken ct) =>
        http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
    public override Task<string> ProjectPath(CancellationToken ct) => throw new NotSupportedException();
    public override Task<Page> List(string path, int offset, CancellationToken ct) => throw new NotSupportedException();
    public override Task<Build?> Favorite(string path, string id, CancellationToken ct) => throw new NotSupportedException();
    public override void Dispose() => http.Dispose();
}
