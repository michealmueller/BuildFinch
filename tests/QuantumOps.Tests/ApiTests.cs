using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace QuantumOps.Tests;

sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => Task.FromResult(respond(request));
}

public class ApiTests
{
    const string ProjectId = "aabbccdd-1122-3344-5566-77889900aabb";
    const string BuildId = "12345678-1234-1234-1234-123456789abc";
    const string Path = $"projects/{ProjectId}/builds";
    const string Download = $"{Path}/{BuildId}/download";
    const string Secret = "fake-test-token";
    const string ArchiveUrl = "https://expo.dev/artifacts/test.apk?signature=private";

    static WebApplicationBuilder Builder(string id, string token)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["EXPO_PROJECT_ID"] = id;
        builder.Configuration["EXPO_TOKEN"] = token;
        return builder;
    }

    static async Task<WebApplication> Start(Func<HttpRequestMessage, HttpResponseMessage>? expo = null,
        Func<HttpRequestMessage, HttpResponseMessage>? file = null)
    {
        var b = expo == null ? Builder("", "") : Builder(ProjectId, Secret);
        b.Services.AddHttpClient("expo").ConfigurePrimaryHttpMessageHandler(() =>
            new Handler(expo ?? (_ => throw new Exception("Unexpected Expo request"))));
        b.Services.AddHttpClient("files").ConfigurePrimaryHttpMessageHandler(() =>
            new Handler(file ?? (_ => throw new Exception("Unexpected archive request"))));
        var app = ApiHost.Create(b);
        await app.StartAsync();
        return app;
    }

    static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    static object Record(string? url = ArchiveUrl, string status = "FINISHED", string project = ProjectId,
        string id = BuildId, string? expirationDate = null) => new
    {
        id, status, project = new { id = project, slug = "mobile", ownerAccount = new { name = "team" } },
        platform = "ANDROID", buildProfile = "preview", gitCommitHash = "abc123", gitCommitMessage = "Test build",
        distribution = "INTERNAL", channel = "preview", initiatingActor = new { displayName = "Tester" },
        completedAt = "2025-01-01T00:02:00Z",
        appVersion = "1.2", appBuildVersion = "42", createdAt = "2025-01-01T00:00:00Z",
        expirationDate, artifacts = new { applicationArchiveUrl = url }
    };
    static HttpResponseMessage One(object item) => Json(new { data = new { builds = new { byId = item } } });
    static HttpResponseMessage List(params object[] builds) =>
        Json(new { data = new { app = new { byId = new { builds, slug = "mobile", ownerAccount = new { name = "team" } } } } });

    [Theory]
    [InlineData("", Secret)]
    [InlineData(ProjectId, " ")]
    [InlineData("invalid", Secret)]
    public void RejectsPartialConfiguration(string id, string token) =>
        Assert.Throws<InvalidOperationException>(() => ApiHost.Create(Builder(id, token)));

    [Fact]
    public async Task SampleModeNeedsNoCredentialsOrExternalRequests()
    {
        await using var app = await Start();
        using var client = app.GetTestClient();
        var health = await client.GetFromJsonAsync<JsonElement>("health");
        Assert.Equal("sample", health.GetProperty("source").GetString());
        using var desktop = new GatewayClient(client);
        var path = await desktop.ProjectPath(default);
        Assert.Equal("projects/sample/builds", path);
        var page = await desktop.List(path, 1, default);
        var item = Assert.Single(page.Builds);
        Assert.Equal("iOS", item.PlatformName);
        Assert.Null(item.PageUrl);
        Assert.Null(item.FileType);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{path}/{BuildId}/download")).StatusCode);
    }

    [Theory]
    [InlineData(Path + "?offset=-1", 400)]
    [InlineData(Path + "?limit=0", 400)]
    [InlineData(Path + "?limit=51", 400)]
    [InlineData(Path + "?limit=abc", 400)]
    [InlineData("projects/other/builds", 404)]
    [InlineData("projects/other/builds/" + BuildId + "/download", 404)]
    [InlineData(Path + "/unknown/download", 404)]
    public async Task RejectsInvalidRequestsBeforeContactingExpo(string route, int status)
    {
        await using var app = await Start(_ => throw new Exception("Unexpected request"));
        Assert.Equal(status, (int)(await app.GetTestClient().GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task DesktopReadsRealApiContractWithoutReceivingPrivateArchiveUrls()
    {
        string? body = null;
        await using var app = await Start(req =>
        {
            Assert.Equal("Bearer " + Secret, req.Headers.Authorization?.ToString());
            Assert.Equal("https://api.expo.dev/graphql", req.RequestUri?.AbsoluteUri);
            body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return List(Record());
        });
        using var http = app.GetTestClient();
        using var desktop = new GatewayClient(http);
        Assert.Equal(Path, await desktop.ProjectPath(default));
        var page = await desktop.List(Path, 20, default);
        var variables = JsonSerializer.Deserialize<JsonElement>(body!).GetProperty("variables");
        Assert.Equal(ProjectId, variables.GetProperty("appId").GetString());
        Assert.Equal(20, variables.GetProperty("offset").GetInt32());
        Assert.Equal(20, variables.GetProperty("limit").GetInt32());
        Assert.Equal("expo", page.Source);
        Assert.Equal("mobile", page.ProjectName);
        var build = Assert.Single(page.Builds);
        Assert.Equal("apk", build.FileType);
        Assert.Equal("Test build", build.GitCommitMessage);
        Assert.Equal("Tester", build.InitiatedBy);
        Assert.Equal("abc123", build.GitCommitHash);
        Assert.Equal("preview", build.Channel);
        Assert.Equal("INTERNAL", build.Distribution);
        Assert.Equal(TimeSpan.FromMinutes(2), build.CompletedAt - build.CreatedAt);
        Assert.Equal($"https://expo.dev/accounts/team/projects/mobile/builds/{BuildId}", build.PageUrl);
        var raw = await http.GetStringAsync(Path);
        Assert.DoesNotContain("signature", raw);
        Assert.DoesNotContain(Secret, raw);
    }

    [Fact]
    public async Task FavoriteResolvesSingleBuildWithoutLeakingArtifact()
    {
        await using var app = await Start(_ => One(Record()));
        using var http = app.GetTestClient();
        using var desktop = new GatewayClient(http);
        var item = await desktop.Favorite(Path, BuildId, default);
        Assert.Equal($"https://expo.dev/accounts/team/projects/mobile/builds/{BuildId}", item?.PageUrl);
        Assert.Equal("Tester", item?.InitiatedBy);
        Assert.DoesNotContain("signature", await http.GetStringAsync($"{Path}/{BuildId}"));
    }

    [Theory]
    [InlineData("foreign", 404)]
    [InlineData("mismatch", 404)]
    [InlineData("upstream", 502)]
    public async Task FavoriteRejectsMismatchesAndFailures(string mode, int code)
    {
        await using var app = await Start(_ => mode switch
        {
            "foreign" => One(Record(project: BuildId)),
            "mismatch" => One(Record(id: ProjectId)),
            _ => new(HttpStatusCode.Forbidden)
        });
        using var http = app.GetTestClient();
        Assert.Equal(code, (int)(await http.GetAsync($"{Path}/{BuildId}")).StatusCode);
        using var desktop = new GatewayClient(http);
        Assert.Null(await desktop.Favorite(Path, BuildId, default));
    }

    [Fact]
    public async Task ListsSupportedFilesAndFlagsExpiredArchives()
    {
        string[] extensions = ["apk", "aab", "ipa", "zip", "tar.gz"];
        var fixtures = extensions.Select(ext => Record($"https://expo.dev/file.{ext}"))
            .Append(Record(expirationDate: "2001-01-01T00:00:00Z")).ToArray();
        await using var app = await Start(_ => List(fixtures));
        using var desktop = new GatewayClient(app.GetTestClient());
        var page = await desktop.List(Path, 0, default);
        Assert.Equal(extensions, page.Builds.Take(5).Select(b => b.FileType));
        Assert.True(page.Builds.Last().Expired);
        Assert.Null(page.Builds.Last().FileType);
    }

    [Theory]
    [InlineData("forbidden")]
    [InlineData("invalid")]
    [InlineData("graphql")]
    [InlineData("offline")]
    [InlineData("missingOwner")]
    public async Task UpstreamFailuresAreSanitized(string mode)
    {
        await using var app = await Start(_ => mode switch
        {
            "forbidden" => new(HttpStatusCode.Forbidden),
            "invalid" => new(HttpStatusCode.OK) { Content = new StringContent(Secret) },
            "graphql" => Json(new { errors = new[] { new { message = Secret } } }),
            "missingOwner" => Json(new { data = new { app = new { byId = new { builds = new object[0] } } } }),
            _ => throw new HttpRequestException(Secret)
        });
        using var response = await app.GetTestClient().GetAsync(Path);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("wrong project", 404)]
    [InlineData("wrong build", 404)]
    [InlineData("expired", 410)]
    [InlineData("building", 410)]
    [InlineData("no file", 410)]
    [InlineData("http://expo.dev/file.apk", 410)]
    [InlineData("https://other.example/file.apk", 410)]
    [InlineData("https://expo.dev:9000/file.apk", 410)]
    [InlineData("https://expo.dev/file.txt", 410)]
    public async Task RefusesUnavailableOrMismatchedDownloads(string mode, int expected)
    {
        await using var app = await Start(_ => One(mode switch
        {
            "wrong project" => Record(project: BuildId),
            "wrong build" => Record(id: ProjectId),
            "expired" => Record(expirationDate: "2000-01-01T00:00:00Z"),
            "building" => Record(status: "IN_PROGRESS"),
            "no file" => Record(null),
            _ => Record(mode)
        }));
        Assert.Equal(expected, (int)(await app.GetTestClient().GetAsync(Download)).StatusCode);
    }

    [Fact]
    public async Task StreamsExactFileWithoutForwardingAuthorization()
    {
        byte[] bytes = [80, 75, 3, 4, 12];
        await using var app = await Start(_ => One(Record()), req =>
        {
            Assert.Equal(ArchiveUrl, req.RequestUri?.AbsoluteUri);
            Assert.Null(req.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        });
        using var response = await app.GetTestClient().GetAsync(Download);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"{BuildId}.apk", response.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(bytes.Length, response.Content.Headers.ContentLength);
        Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync());
        var receipt = Assert.Single(response.Headers.GetValues("X-QuantumOps-Receipt"));
        var client = app.GetTestClient();
        var summary = await client.GetFromJsonAsync<JsonElement>($"{Path}/{BuildId}/checksums/{receipt}");
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
            summary.GetProperty("sha256").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Path}/{ProjectId}/checksums/{receipt}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"projects/other/builds/{BuildId}/checksums/{receipt}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Path}/{BuildId}/checksums/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task SimultaneousDownloadsUseIndependentReceiptsAndVerifyThroughDesktop()
    {
        int number = 0;
        await using var app = await Start(_ => One(Record()), _ => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([(byte)Interlocked.Increment(ref number), 2, 3])
        });
        using var api = new GatewayClient(app.GetTestClient());
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var results = await Task.WhenAll(new[] { "a", "b" }.Select(name => api.Download(Path,
                DesktopTests.Item(BuildId), System.IO.Path.Combine(dir.FullName, name), new Progress<TransferProgress>(), default)));
            Assert.All(results, r => Assert.True(r.ServerChecked));
            Assert.NotEqual(results[0].Sha256, results[1].Sha256);
        }
        finally
        {
            foreach (var file in dir.GetFiles()) file.Delete();
            dir.Delete();
        }
    }

    [Theory]
    [InlineData(403, "text/plain", "denied")]
    [InlineData(200, "text/html", "login")]
    [InlineData(200, "application/json", "{}")]
    [InlineData(206, "application/octet-stream", "partial")]
    [InlineData(200, "application/octet-stream", "")]
    public async Task StorageErrorsDoNotBecomeDownloads(int code, string media, string body)
    {
        await using var app = await Start(_ => One(Record()), _ => new((HttpStatusCode)code)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, media) });
        Assert.Equal(HttpStatusCode.BadGateway, (await app.GetTestClient().GetAsync(Download)).StatusCode);
    }
}
