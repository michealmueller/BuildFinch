using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using QuantumOps;

// Explicit opt-in only. Use a known checksum independent of the API under test.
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

await using var server = WebApplication.CreateBuilder().Build();
server.Urls.Add("http://127.0.0.1:0");
using var cancel = new CancellationTokenSource();
var bytes = new byte[400_000];
Random.Shared.NextBytes(bytes);
server.MapGet("/builds/{id}/download", async (string id, HttpContext context) =>
{
    if (id == "missing") { context.Response.StatusCode = 410; return; }
    if (id != "cancel") context.Response.ContentLength = bytes.Length;
    await context.Response.Body.WriteAsync(bytes.AsMemory(0, 1024));
    if (id == "cancel")
    {
        cancel.Cancel();
        return;
    }
    await context.Response.Body.WriteAsync(bytes.AsMemory(1024));
});
await server.StartAsync();
using var api = new GatewayClient(new HttpClient { BaseAddress = new Uri(server.Urls.Single()) });
var dir = Directory.CreateTempSubdirectory();
var destination = Path.Combine(dir.FullName, "build.apk");
var b = new Build("success", "ANDROID", "FINISHED", "preview", "1", "1", DateTimeOffset.UtcNow, false, "apk", null);
try
{
    foreach (string mode in new[] { "success", "missing", "cancel" })
    {
        try
        {
            await api.Download("builds", b with { Id = mode }, destination, new Progress<TransferProgress>(), cancel.Token);
            if (mode != "success") throw new Exception("Unexpected success");
        }
        catch (OperationCanceledException) when (mode == "cancel") { }
        catch (HttpRequestException ex) when (mode == "missing" && (int?)ex.StatusCode == 410) { }
        if (!File.ReadAllBytes(destination).SequenceEqual(bytes) || dir.GetFiles().Length != 1)
            throw new Exception("Download changed existing data or left a temporary file.");
        Console.WriteLine($"Passed {mode}");
    }
}
finally
{
    File.Delete(destination);
    dir.Delete();
    await server.StopAsync();
}
