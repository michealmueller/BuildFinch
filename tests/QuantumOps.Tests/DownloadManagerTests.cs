using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Avalonia.Headless.XUnit;
using static QuantumOps.Tests.DesktopTests;

namespace QuantumOps.Tests;

public sealed class DownloadManagerTests : IDisposable
{
    const string Project = "projects/demo/builds";
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    string FileAt(string name) => Path.Combine(dir.FullName, name);
    string Log => FileAt("history.json");
    public void Dispose()
    {
        foreach (var file in dir.GetFiles()) file.Delete();
        dir.Delete();
    }

    static async Task Until(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!done()) await Task.Delay(10, timeout.Token);
    }

    // Let the test release exactly one chunk. No network or timing assumptions.
    sealed class ControlledStream() : MemoryStream([1, 2, 3, 4])
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Release.Task.WaitAsync(ct);
            return await base.ReadAsync(buffer[..2], ct);
        }
    }

    [AvaloniaFact]
    public async Task ParallelLimitFifoAndDuplicateGuards()
    {
        var streams = new List<ControlledStream>();
        using var client = Client(_ =>
        {
            var stream = new ControlledStream();
            streams.Add(stream);
            return new(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        });
        var manager = new DownloadManager(client, Log);
        Assert.True(manager.Enqueue(Project, Item("one"), FileAt("a")));
        Assert.False(manager.Enqueue(Project, Item("one"), FileAt("b")));
        Assert.False(manager.Enqueue(Project, Item("two"), FileAt("a")));
        Assert.True(manager.Enqueue(Project, Item("two"), FileAt("b")));
        Assert.True(manager.Enqueue(Project, Item("three"), FileAt("c")));
        Assert.True(manager.Enqueue(Project, Item("four"), FileAt("d")));
        Assert.Equal(2, streams.Count);
        Assert.Equal(DownloadState.Queued, manager.Jobs[2].State);
        manager.Cancel(manager.Jobs[3]);
        Assert.Equal(DownloadState.Canceled, Assert.Single(manager.History).State);
        Assert.False(File.Exists(FileAt("d")));
        streams[0].Release.SetResult();
        await Until(() => streams.Count == 3);
        Assert.True(manager.Saved(Project, "one"));
        Assert.False(manager.Saved("other", "one"));
        Assert.Equal(DownloadState.Downloading, manager.Jobs[1].State);
        streams[1].Release.SetResult();
        streams[2].Release.SetResult();
        await Until(() => manager.Jobs.Count == 0);
        Assert.Equal(3, manager.History.Count(r => r.State == DownloadState.Completed));
    }

    [AvaloniaFact]
    public async Task PausingHoldsStreamAndResumingCompletesOriginalTransfer()
    {
        var stream = new ControlledStream();
        int requests = 0;
        using var client = Client(_ =>
        {
            requests++;
            return new(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        });
        var manager = new DownloadManager(client, Log);
        manager.Enqueue(Project, Item(), FileAt("app.apk"));
        var job = Assert.Single(manager.Jobs);
        manager.TogglePause(job);
        Assert.Equal(DownloadState.Paused, job.State);
        stream.Release.SetResult();
        await Until(() => stream.Position == 2);
        Assert.False(File.Exists(job.Destination));
        manager.TogglePause(job);
        await Until(() => !manager.Jobs.Any());
        Assert.Equal(1, requests);
        Assert.Equal(new byte[] {1, 2, 3, 4}, File.ReadAllBytes(job.Destination));
        Assert.Equal(DownloadState.Completed, job.State);
    }

    [AvaloniaFact]
    public async Task ShutdownCancelsPausedAndQueuedTransfersAndPreservesDestination()
    {
        var stream = new ControlledStream();
        using var client = Client(_ => new(HttpStatusCode.OK) { Content = new StreamContent(stream) });
        var manager = new DownloadManager(client, Log);
        manager.Configure(1, dir.FullName);
        File.WriteAllText(FileAt("app"), "old");
        manager.Enqueue(Project, Item("a"), FileAt("app"));
        manager.Enqueue(Project, Item("b"), FileAt("queued"));
        manager.TogglePause(manager.Jobs[0]);
        stream.Release.SetResult();
        await Until(() => stream.Position == 2);
        manager.Shutdown();
        await Until(() => manager.Jobs.Count == 0);
        Assert.Equal(2, manager.History.Count);
        Assert.All(manager.History, h => Assert.Equal(DownloadState.Canceled, h.State));
        Assert.Equal("old", File.ReadAllText(FileAt("app")));
        Assert.Empty(dir.GetFiles("*.part"));
        Assert.False(File.Exists(FileAt("queued")));
    }

    [AvaloniaFact]
    public async Task HistoryAndPreferencesSurviveRestartAndRecheckDetectsChanges()
    {
        byte[] bytes = [80,75,3,4];
        using var client = Client(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var manager = new DownloadManager(client, Log);
        manager.Configure(3, dir.FullName);
        var path = FileAt("app.apk");
        manager.Enqueue(Project, Item() with { GitCommitMessage = "private metadata" }, path);
        await Until(() => manager.Jobs.Count == 0);
        var reopened = new DownloadManager(client, Log);
        var record = Assert.Single(reopened.History);
        Assert.Equal(3, reopened.Limit);
        Assert.Equal(dir.FullName, reopened.Folder);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), record.Result!.Sha256);
        Assert.False(record.Result.ServerChecked);
        Assert.DoesNotContain("private metadata", File.ReadAllText(Log));
        Assert.DoesNotContain("expo.dev", File.ReadAllText(Log));
        Assert.Equal("SHA-256 matches", await record.Verify(default));
        File.WriteAllBytes(path, [80,75,3,9]);
        Assert.Equal("Checksum mismatch", await record.Verify(default));
        reopened.ClearHistory();
        Assert.True(File.Exists(path));
        Assert.Empty(new DownloadManager(client, Log).History);
        File.Delete(path);
        Assert.Equal("File missing", await record.Verify(default));
    }

    [Theory]
    [InlineData("mismatch")]
    [InlineData("expired")]
    [InlineData("invalid")]
    public async Task FailedReceiptsCannotOverwriteExistingFiles(string mode)
    {
        var receipt = Guid.NewGuid().ToString();
        using var client = Client(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/download"))
            {
                var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1,2,3]) };
                res.Headers.Add("X-QuantumOps-Receipt", mode == "invalid" ? "../other" : receipt);
                return res;
            }
            Assert.EndsWith("/checksums/" + receipt, req.RequestUri.AbsolutePath);
            return mode == "expired" ? new(HttpStatusCode.NotFound) :
                new(HttpStatusCode.OK) { Content = JsonContent.Create(new { sha256 = new string('A', 64) }) };
        });
        var path = FileAt("existing.apk");
        File.WriteAllText(path, "keep");
        var ex = await Record.ExceptionAsync(() => client.Download(Project, Item(), path, new Progress<TransferProgress>(), default));
        if (mode == "expired") Assert.IsType<HttpRequestException>(ex);
        else Assert.IsType<InvalidDataException>(ex);
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Empty(dir.GetFiles("*.part"));
    }

    [Fact]
    public void CorruptHistoryIsPreservedAndLimitsAreValidated()
    {
        File.WriteAllText(Log, "{");
        using var client = Client(_ => throw new Exception());
        var manager = new DownloadManager(client, Log);
        Assert.NotNull(manager.Warning);
        Assert.Empty(manager.History);
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.Configure(0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.Configure(5, null));
        manager.Configure(1, null);
        Assert.Equal("{", File.ReadAllText(Log));
    }

    [Fact]
    public void ProgressSupportsUnknownSizeAndEstimatedTime()
    {
        var p = new TransferProgress(1024, 4096, 1024);
        Assert.Equal(25, p.Percent);
        Assert.Contains("left", p.Display);
        Assert.Contains("KiB/s", p.Display);
        var chunked = p with { Total = null };
        Assert.Null(chunked.Percent);
        Assert.DoesNotContain("left", chunked.Display);
    }
}
