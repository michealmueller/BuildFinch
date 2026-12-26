using System.Net;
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

    sealed class CorruptOnVerification(DirectoryInfo folder) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value)
        {
            if (value.Checking) File.WriteAllBytes(folder.GetFiles("*.part").Single().FullName, [9, 8, 7]);
        }
    }

    [Fact]
    public async Task ChecksumMismatchPreservesDestinationAndRemovesPartialFile()
    {
        var target = FileAt("app.apk");
        File.WriteAllText(target, "previous build");
        using var client = Client(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.Download(Project, Item(), target, new CorruptOnVerification(dir), default));
        Assert.Equal("Saved file checksum mismatch.", error.Message);
        Assert.Equal("previous build", File.ReadAllText(target));
        Assert.Empty(dir.GetFiles("*.part"));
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

    [Fact]
    public async Task PriorHistoryStillVerifiesUsingTheSavedDigest()
    {
        var path = FileAt("legacy.apk");
        File.WriteAllBytes(path, [1, 2, 3]);
        var digest = await BuildsClient.HashFile(path, default);
        File.WriteAllText(Log, System.Text.Json.JsonSerializer.Serialize(new {
            Limit = 2, History = new[] { new { Project, BuildId = Item().Id, FileType = "apk", Destination = path,
                State = DownloadState.Completed, Result = new { Bytes = 3, Sha256 = digest, ServerChecked = true } } }
        }));
        using var client = new FixtureClient();
        var record = Assert.Single(new DownloadManager(client, Log).History);
        Assert.Equal("SHA-256 matches", await record.Verify(default));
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
