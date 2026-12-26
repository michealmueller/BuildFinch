using System.Net;
using System.Net.Http.Json;

namespace QuantumOps.Tests;

public class DesktopTests
{
    internal static Build Item(string id = "12345678-5678-1234-5678-901234567890") =>
        new(id, "ANDROID", "FINISHED", "production", "1.2.3", "42", DateTimeOffset.UnixEpoch,
            false, "apk", $"https://expo.dev/accounts/team/projects/mobile/builds/{id}");

    internal static BuildsClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new GatewayClient(new HttpClient(new Handler(respond)) { BaseAddress = new Uri("http://local.test/") });

    [Theory]
    [InlineData("FINISHED", "Finished")]
    [InlineData("ERRORED", "Failed")]
    [InlineData("IN_PROGRESS", "Building")]
    [InlineData("IN_QUEUE", "Queued")]
    [InlineData("CANCELED", "Canceled")]
    [InlineData("NEW_STATE", "NEW STATE")]
    public void StatusLabels(string code, string label) =>
        Assert.Equal(label, (Item() with { Status = code }).StatusName);

    [Fact]
    public void SuggestedNameHandlesShortIdsAndUnsafeCharacters()
    {
        var build = Item("a/b") with { AppVersion = "1:2", AppBuildVersion = null };
        Assert.Equal("Expo-Android-1_2--a_b.apk", build.FileName);
    }

    [Fact]
    public async Task EmptyCatalogFailsClearly()
    {
        using var client = Client(_ => new(HttpStatusCode.OK) { Content = JsonContent.Create(new Catalog([])) });
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ProjectPath(default));
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("truncated")]
    [InlineData("html")]
    [InlineData("json")]
    [InlineData("partial")]
    [InlineData("cancel")]
    public async Task OnlyCompletedTransfersReplaceAnExistingFile(string mode)
    {
        var dir = Directory.CreateTempSubdirectory();
        var target = Path.Combine(dir.FullName, "existing file.apk");
        byte[] original = [1, 2, 3];
        byte[] bytes = new byte[400_000];
        new Random(1).NextBytes(bytes);
        await File.WriteAllBytesAsync(target, original);
        using var cancel = new CancellationTokenSource();
        var item = Item();
        using var client = Client(req =>
        {
            Assert.Equal($"/builds/{item.Id}/download", req.RequestUri?.AbsolutePath);
            HttpContent content = mode switch
            {
                "empty" => new ByteArrayContent([]),
                "html" => new StringContent("Login", System.Text.Encoding.UTF8, "text/html"),
                "json" => JsonContent.Create(new { message = "Failed" }),
                "cancel" => new StreamContent(new CancelDuringRead(bytes, cancel)),
                _ => new ByteArrayContent(bytes)
            };
            if (mode == "truncated") content.Headers.ContentLength = bytes.Length + 1;
            return new(mode switch
            {
                "missing" => HttpStatusCode.Gone, "partial" => HttpStatusCode.PartialContent, _ => HttpStatusCode.OK
            }) { Content = content };
        });
        try
        {
            Task Run() => client.Download("builds", item, target, new Progress<TransferProgress>(), cancel.Token);
            switch (mode)
            {
                case "complete": await Run(); break;
                case "missing": await Assert.ThrowsAsync<HttpRequestException>(Run); break;
                case "cancel": await Assert.ThrowsAnyAsync<OperationCanceledException>(Run); break;
                default: await Assert.ThrowsAsync<InvalidDataException>(Run); break;
            }
            Assert.Equal(mode == "complete" ? bytes : original, await File.ReadAllBytesAsync(target));
            Assert.Equal(target, Assert.Single(Directory.GetFiles(dir.FullName)));
        }
        finally
        {
            File.Delete(target);
            dir.Delete();
        }
    }

    sealed class CancelDuringRead(byte[] bytes, CancellationTokenSource cancel) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Position > 0) cancel.Cancel();
            return base.ReadAsync(buffer, ct);
        }
    }
}
