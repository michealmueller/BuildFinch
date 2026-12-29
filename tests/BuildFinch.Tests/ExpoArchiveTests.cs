using System.Net;
using System.Text.Json;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static object ArchiveRow(string? url = PrivateUrl, string status = "FINISHED",
        string project = TestProject.Id, string id = BuildId, string? expirationDate = null) => new
    {
        id, status, project = new { id = project, slug = "mobile", ownerAccount = new { name = "team" } },
        platform = "ANDROID", buildProfile = "preview", gitCommitHash = "abc123", gitCommitMessage = "Test build",
        distribution = "INTERNAL", channel = "preview", initiatingActor = new { displayName = "Tester" },
        completedAt = "2025-01-01T00:02:00Z", appVersion = "1.2", appBuildVersion = "42",
        createdAt = "2025-01-01T00:00:00Z", expirationDate, artifacts = new { applicationArchiveUrl = url }
    };

    static HttpResponseMessage ArchiveLookup(object row) => Data(new { data = new { builds = new { byId = row } } });

    [Theory]
    [InlineData("apk")]
    [InlineData("aab")]
    [InlineData("ipa")]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public async Task FavoriteResolvesSupportedArchivesWithoutExposingSignedLinks(string extension)
    {
        using var client = Direct(req => Variables(req).TryGetProperty("appId", out _) ? ExpoPage() :
            ArchiveLookup(ArchiveRow($"https://expo.dev/file.{extension}?signature=private")));
        await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        var row = await client.Favorite(TestProject.Key, BuildId, TestContext.Current.CancellationToken);
        Assert.NotNull(row);
        Assert.Equal(extension, row.FileType);
        Assert.EndsWith("." + extension, row.FileName);
        Assert.Equal("Tester", row.InitiatedBy);
        Assert.Equal("Test build", row.GitCommitMessage);
        Assert.Equal("abc123", row.GitCommitHash);
        Assert.Equal("preview", row.Channel);
        Assert.Equal("INTERNAL", row.Distribution);
        Assert.Equal(TimeSpan.FromMinutes(2), row.CompletedAt - row.CreatedAt);
        Assert.Equal($"https://expo.dev/accounts/team/projects/mobile/builds/{BuildId}", row.PageUrl);
        Assert.DoesNotContain("signature", JsonSerializer.Serialize(row));
    }

    [Theory]
    [InlineData("wrong project")]
    [InlineData("wrong build")]
    [InlineData("denied")]
    public async Task FavoriteRejectsMismatchedAndUnauthorizedResponses(string mode)
    {
        using var client = Direct(req => Variables(req).TryGetProperty("appId", out _) ? ExpoPage() : mode switch
        {
            "wrong project" => ArchiveLookup(ArchiveRow(project: OtherProject)),
            "wrong build" => ArchiveLookup(ArchiveRow(id: OtherBuild)),
            _ => new(HttpStatusCode.Forbidden)
        });
        await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        Assert.Null(await client.Favorite(TestProject.Key, BuildId, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("building")]
    [InlineData("missing")]
    [InlineData("https://expo.dev/file.txt")]
    [InlineData("https://expo.dev:9000/file.apk")]
    [InlineData("https://expo.dev/file.ipa")]
    public async Task DownloadRechecksStatusExpiryAndFileTypeBeforeOpeningStorage(string mode)
    {
        var row = mode switch
        {
            "expired" => ArchiveRow(expirationDate: "2000-01-01T00:00:00Z"),
            "building" => ArchiveRow(status: "IN_PROGRESS"),
            "missing" => ArchiveRow(null),
            _ => ArchiveRow(mode)
        };
        using var client = Direct(req => Variables(req).TryGetProperty("appId", out _) ? ExpoPage() : ArchiveLookup(row));
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.Download(TestProject.Key, page.Builds.Single(), "unused.apk",
                new Progress<TransferProgress>(), TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Gone, failure.StatusCode);
    }

    [Theory]
    [InlineData(403, "text/plain", "denied")]
    [InlineData(200, "text/html", "login")]
    [InlineData(200, "application/json", "{}")]
    [InlineData(206, "application/octet-stream", "partial")]
    [InlineData(200, "application/octet-stream", "")]
    public async Task StorageErrorsLeaveTheOriginalFileIntact(int code, string media, string body)
    {
        using var client = Direct(req => Variables(req).TryGetProperty("appId", out _) ? ExpoPage() :
            ArchiveLookup(ArchiveRow()), req =>
            {
                Assert.Null(req.Headers.Authorization);
                return new((HttpStatusCode)code) { Content = new StringContent(body, System.Text.Encoding.UTF8, media) };
            });
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        var dir = Directory.CreateTempSubdirectory();
        var file = Path.Combine(dir.FullName, "existing.apk");
        try
        {
            File.WriteAllText(file, "original");
            var error = await Record.ExceptionAsync(() =>
                client.Download(TestProject.Key, page.Builds.Single(), file,
                    new Progress<TransferProgress>(), TestContext.Current.CancellationToken));
            if (code == 403) Assert.IsType<HttpRequestException>(error);
            else Assert.IsType<InvalidDataException>(error);
            Assert.Equal("original", File.ReadAllText(file));
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task SimultaneousDownloadsVerifyEachFileIndependently()
    {
        int number = 0;
        using var client = Direct(req => Variables(req).TryGetProperty("appId", out _) ? ExpoPage() :
            ArchiveLookup(ArchiveRow()), _ => new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([(byte)Interlocked.Increment(ref number), 2, 3])
            });
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var results = await Task.WhenAll(new[] { "a", "b" }.Select(async name =>
            {
                var file = Path.Combine(dir.FullName, name);
                var result = await client.Download(TestProject.Key, page.Builds.Single(), file,
                    new Progress<TransferProgress>(), default);
                Assert.Equal(result.Sha256, await BuildsClient.HashFile(file, default));
                return result;
            }));
            Assert.NotEqual(results[0].Sha256, results[1].Sha256);
        }
        finally { dir.Delete(true); }
    }
}
