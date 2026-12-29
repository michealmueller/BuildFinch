using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BuildFinch.Tests;

public class BuildControlTests
{
    [Theory]
    [InlineData("ANDROID", "IN_QUEUE", "cancelBuild")]
    [InlineData("ANDROID", "ERRORED", "retryAndroidBuild")]
    [InlineData("IOS", "ERRORED", "retryIosBuild")]
    [InlineData("IOS", "FINISHED", null)]
    public async Task BuildActionChecksProjectAndStatusBeforeMutation(string platform, string status, string? expected)
    {
        var id = Guid.NewGuid().ToString("D");
        var project = new { id = TestProject.Id };
        var current = status;
        int mutations = 0;
        using var client = new ExpoClient(new Handler(r =>
        {
            using var input = JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var query = input.RootElement.GetProperty("query").GetString()!;
            if (query.StartsWith("mutation"))
            {
                mutations++;
                Assert.Contains("result:" + expected + "(buildId:$id)", query);
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new { build = new { result = new { id, project } } } }) };
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new { builds = new
                { byId = new { id, project, platform, status = current, createdAt = "2026-01-01T00:00:00Z" } } } }) };
        }), new Handler(_ => throw new Exception()));
        client.RetryWithSavedCredential("fictional.session-001", TestProject.Id);
        var build = DesktopTests.Item(id) with { Platform = platform, Status = status };
        var ct = TestContext.Current.CancellationToken;
        if (expected != null) Assert.Equal(id, await client.ChangeBuild(TestProject.Key, build, ct));
        current = "FINISHED";
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ChangeBuild(TestProject.Key, build, ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ChangeBuild("other", build, ct));
        Assert.Equal(expected == null ? 0 : 1, mutations);
    }
}
