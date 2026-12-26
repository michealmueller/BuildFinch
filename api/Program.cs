using QuantumOps.Expo;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

ApiHost.Create(WebApplication.CreateBuilder(args)).Run();
public static class ApiHost
{
    public static WebApplication Create(WebApplicationBuilder builder)
    {
        var project = builder.Configuration["EXPO_PROJECT_ID"]?.Trim();
        var token = builder.Configuration["EXPO_TOKEN"]?.Trim();
        var sample = string.IsNullOrEmpty(project) && string.IsNullOrEmpty(token);
        if (!sample && (!Guid.TryParse(project, out _) || string.IsNullOrEmpty(token)))
            throw new InvalidOperationException("Set both EXPO_PROJECT_ID (UUID) and EXPO_TOKEN, or neither for samples.");

        var id = sample ? "sample" : project!;
        var source = sample ? "sample" : "expo";
        builder.Services.AddHttpClient("expo", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        });
        builder.Services.AddHttpClient("files").RemoveAllLoggers();
        builder.Services.AddMemoryCache();
        var app = builder.Build();
        app.MapGet("/health", () => new { status = "ok", source });
        app.MapGet("/projects", () => new { source, projects = new[] { new { id } } });

        app.MapGet("/projects/{projectId}/builds", async Task<IResult> (
            string projectId, int? offset, int? limit, IHttpClientFactory clients, CancellationToken ct) =>
        {
            if (projectId != id) return Results.NotFound();
            var start = offset ?? 0;
            var count = limit ?? 20;
            if (start < 0 || count is < 1 or > 50)
                return Results.BadRequest("Use offset >= 0 and limit between 1 and 50.");
            if (sample)
            {
                Build[] examples = [
                    new("sample-142", "ANDROID", "FINISHED", "preview", "2.6.0", "142", "2026-01-02T12:00:00Z"),
                    new("sample-141", "IOS", "IN_PROGRESS", "preview", "2.6.0", "141", "2026-01-02T11:00:00Z")
                ];
                return Results.Ok(new { source, projectName = "Sample", builds = examples.Skip(start).Take(count).Select(b => b.Summary(null)) });
            }
            var result = await Query(clients, Queries.List, new { appId = id, offset = start, limit = count }, ct);
            if (result?.App?.ById is not { Builds: { } builds, OwnerAccount.Name: { Length: > 0 }, Slug.Length: > 0 } p)
                return Results.Problem("Could not list Expo builds.", statusCode: 502);
            var prefix = Queries.PagePrefix(p.OwnerAccount.Name, p.Slug);
            return Results.Ok(new { source, projectName = p.Slug, builds = builds.Select(b => b.Summary(prefix)) });
        });

        // Retrieve older favorites without walking through every page of history.
        app.MapGet("/projects/{projectId}/builds/{buildId:guid}", async Task<IResult> (
            string projectId, Guid buildId, IHttpClientFactory clients, CancellationToken ct) =>
        {
            if (sample || projectId != id) return Results.NotFound();
            var result = await Query(clients, Queries.ById, new { id = buildId }, ct);
            if (result is null) return Results.Problem("Could not resolve build.", statusCode: 502);
            if (result.Builds?.ById is not { } b || b.Id != buildId.ToString() ||
                b.Project is not { Slug.Length: > 0, OwnerAccount.Name: { Length: > 0 } } p || p.Id != id)
                return Results.NotFound();
            return Results.Ok(b.Summary(Queries.PagePrefix(p.OwnerAccount.Name, p.Slug)));
        });

        // A digest is only known at EOF. Keep a short-lived receipt specific to this
        // transfer, so simultaneous downloads of the same build cannot race.
        app.MapGet("/projects/{projectId}/builds/{buildId:guid}/checksums/{receipt:guid}", async Task<IResult> (
            string projectId, Guid buildId, Guid receipt, IMemoryCache cache, CancellationToken ct) =>
        {
            if (sample || projectId != id ||
                !cache.TryGetValue((buildId, receipt), out Task<string?>? pending) || pending == null)
                return Results.NotFound();
            var sha256 = await pending.WaitAsync(ct);
            return sha256 == null ? Results.NotFound() : Results.Ok(new { sha256 });
        });

        app.MapGet("/projects/{projectId}/builds/{buildId:guid}/download", async Task<IResult> (
            string projectId, Guid buildId, IHttpClientFactory clients, HttpContext context, IMemoryCache cache, CancellationToken ct) =>
        {
            if (sample || projectId != id) return Results.NotFound();
            var result = await Query(clients, Queries.Download, new { id = buildId }, ct);
            if (result is null) return Results.Problem("Could not resolve build.", statusCode: 502);
            if (result.Builds?.ById is not { } build || build.Project?.Id != id || build.Id != buildId.ToString())
                return Results.NotFound();
            if (build.FileType is not { } type) return Results.StatusCode(410);
            // Never send the Expo API token to storage or accept a URL from the desktop.
            using var http = clients.CreateClient("files");
            var receipt = Guid.NewGuid();
            var resultHash = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                using var file = await http.GetAsync(build.Artifacts!.ApplicationArchiveUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                if (file.StatusCode != System.Net.HttpStatusCode.OK || file.Content.Headers.ContentLength == 0 ||
                    file.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() is "text/html" or "application/json")
                    return Results.Problem("Archive unavailable.", statusCode: 502);
                context.Response.ContentLength = file.Content.Headers.ContentLength;
                context.Response.ContentType = "application/octet-stream";
                context.Response.Headers.ContentDisposition = $"attachment; filename={buildId}.{type}";
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["X-QuantumOps-Receipt"] = receipt.ToString();
                _ = cache.Set((buildId, receipt), resultHash.Task, TimeSpan.FromHours(6));
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var stream = await file.Content.ReadAsStreamAsync(ct);
                var buffer = new byte[81920];
                long size = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    size += read;
                    await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                if (size == 0 || file.Content.Headers.ContentLength is long expected && size != expected)
                    throw new IOException("Incomplete archive.");
                resultHash.SetResult(Convert.ToHexString(hash.GetHashAndReset()));
                _ = cache.Set((buildId, receipt), resultHash.Task, TimeSpan.FromMinutes(30));
                return Results.Empty;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException)
            {
                if (context.Response.HasStarted) { context.Abort(); return Results.Empty; }
                context.Response.Clear();
                return Results.Problem("Archive transfer failed.", statusCode: 502);
            }
            finally
            {
                if (resultHash.TrySetResult(null)) cache.Remove((buildId, receipt));
            }
        });
        return app;

        static async Task<ExpoData?> Query(IHttpClientFactory clients, string query, object variables, CancellationToken ct)
        {
            try
            {
                using var client = clients.CreateClient("expo");
                using var response = await client.PostAsJsonAsync("https://api.expo.dev/graphql", new { query, variables }, ct);
                response.EnsureSuccessStatusCode();
                var result = await response.Content.ReadFromJsonAsync<ExpoResponse>(ct);
                return result?.Errors is { Length: > 0 } ? null : result?.Data;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { return null; }
        }
    }
}
