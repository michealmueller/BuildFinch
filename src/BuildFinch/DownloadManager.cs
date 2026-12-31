using System.Text.Json;

namespace BuildFinch;

enum DownloadState { Queued, Downloading, Paused, Checking, Completed, Canceled, Failed }

sealed class DownloadJob(string project, Build build, string destination)
{
    public bool Automatic { get; init; }
    public bool Overwrite { get; init; } = true;
    public string Project { get; } = project;
    public Build Build { get; } = build;
    public string Destination { get; } = destination;
    public DownloadState State { get; internal set; } = DownloadState.Queued;
    public TransferProgress? Progress { get; internal set; }
    internal CancellationTokenSource Stop { get; } = new();
    internal PauseGate Gate { get; } = new();
}

record DownloadRecord(string Project, string BuildId, string Platform, string? Version, string? Number,
    string FileType, string Destination, DateTimeOffset Finished, DownloadState State,
    DownloadResult? Result, string? Error, string? Profile = null, bool Automatic = false)
{
    public Build RetryBuild() => new(BuildId, Platform, "FINISHED", Profile, Version, Number, Finished, false, FileType, null);
    public async Task<string> Verify(CancellationToken ct)
    {
        if (Result == null) return "No checksum";
        if (!File.Exists(Destination)) return "File missing";
        try
        {
            var current = await BuildsClient.HashFile(Destination, ct);
            return current == Result.Sha256 ? "SHA-256 matches" : "Checksum mismatch";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Cannot read file"; }
    }
}

record DownloadLog(int Limit, string? Folder, List<DownloadRecord> History);

// Mutations happen on the window's synchronization context. Only the transfer and
// hashing operations run off that context. Paused jobs retain their network slot.
sealed class DownloadManager
{
    readonly BuildsClient api;
    readonly string file;
    readonly List<DownloadJob> jobs = [];
    DownloadLog log = new(2, null, []);
    bool unreadable, stopping;
    public string? Warning { get; private set; }
    public IReadOnlyList<DownloadRecord> History => log.History;
    public IReadOnlyList<DownloadJob> Jobs => jobs;
    public int Limit => log.Limit;
    public string? Folder => log.Folder;
    public event Action? Changed;
    public event Action? Started;
    public event Action<DownloadJob>? Advanced;
    public event Action<DownloadRecord>? Finished;

    public DownloadManager(BuildsClient api, string? file = null)
    {
        this.api = api;
        this.file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BuildFinch", "downloads.json");
        if (PrivateSession.Enabled || !File.Exists(this.file)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<DownloadLog>(File.ReadAllText(this.file));
            if (loaded?.History == null || loaded.Limit is < 1 or > 4 ||
                loaded.History.Any(r => r == null || string.IsNullOrWhiteSpace(r.Project) ||
                    string.IsNullOrWhiteSpace(r.BuildId) || !Path.IsPathFullyQualified(r.Destination ?? "") ||
                    r.FileType is not ("apk" or "ipa" or "aab" or "zip" or "tar.gz")))
                throw new JsonException();
            log = loaded;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            unreadable = true;
            Warning = "Cannot read download history. Changes will stay in this session.";
        }
    }

    void Save()
    {
        if (PrivateSession.Enabled || unreadable) return;
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(log));
                File.Move(temp, file, true);
                Warning = null;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warning = "Cannot save history. Check the application data folder.";
        }
    }

    public void Configure(int limit, string? folder)
    {
        if (limit is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(limit));
        log = log with { Limit = limit, Folder = folder };
        Save();
        Schedule();
    }

    public void ClearHistory(string? project = null)
    {
        if (project == null) log.History.Clear();
        else log.History.RemoveAll(item => item.Project == project);
        Save();
        Changed?.Invoke();
    }

    public bool Active(string project, string id) => jobs.Any(j => j.Project == project && j.Build.Id == id);
    // History is newest first. Only the last successful writer owns a destination.
    public bool Saved(string project, string id) =>
        log.History.Where(r => r.Result != null && r.State == DownloadState.Completed)
            .DistinctBy(r => r.Destination, StringComparer.OrdinalIgnoreCase)
            .Any(r => r.Project == project && r.BuildId == id && File.Exists(r.Destination));

    public DownloadRecord[] Failed(string project) => History.Where(r => r.Project == project)
        .DistinctBy(r => r.BuildId).Where(r => r.State == DownloadState.Failed && !Active(project, r.BuildId)).ToArray();

    public int RetryFailed(string project, string folder, IEnumerable<DownloadRecord> selection, string? slug)
    {
        int queued = 0;
        var allowed = Failed(project).ToHashSet();
        foreach (var entry in selection)
        {
            if (!allowed.Remove(entry)) continue;
            var build = entry.RetryBuild() with { ProjectSlug = slug };
            var destination = Path.Combine(folder, build.FileName);
            // A new file may appear after this check. The final move must also refuse replacement.
            if (Path.Exists(destination)) continue;
            if (Enqueue(project, build, destination, overwrite: false)) queued++;
        }
        return queued;
    }

    public async Task<string> Locate(DownloadRecord entry, string destination, CancellationToken ct)
    {
        if (entry.Result == null || !Path.IsPathFullyQualified(destination)) return "Choose a local file.";
        var candidate = entry with { Destination = destination, Automatic = false };
        var status = await candidate.Verify(ct);
        if (status != "SHA-256 matches") return status + ". History unchanged.";
        var index = log.History.IndexOf(entry);
        if (index < 0) return "History changed. Try again.";
        log.History[index] = candidate;
        Save();
        Changed?.Invoke();
        return Warning ?? "File located. SHA-256 matches.";
    }

    public bool Enqueue(string project, Build build, string destination, bool overwrite = true, bool automatic = false)
    {
        destination = Path.GetFullPath(destination);
        if (stopping || build.FileType == null || Active(project, build.Id) ||
            jobs.Any(j => string.Equals(j.Destination, destination, StringComparison.OrdinalIgnoreCase))) return false;
        jobs.Add(new(project, build, destination) { Overwrite = overwrite && !automatic, Automatic = automatic });
        Schedule();
        return true;
    }

    public void TogglePause(DownloadJob job)
    {
        if (!jobs.Contains(job)) return;
        if (job.State == DownloadState.Downloading)
        {
            job.Gate.Pause();
            job.State = DownloadState.Paused;
        }
        else if (job.State == DownloadState.Paused)
        {
            job.State = DownloadState.Downloading;
            job.Gate.Resume();
        }
        Changed?.Invoke();
    }

    public void Cancel(DownloadJob job)
    {
        if (!jobs.Contains(job)) return;
        if (job.State == DownloadState.Queued) Complete(job, DownloadState.Canceled);
        else job.Stop.Cancel();
    }

    public void Shutdown()
    {
        stopping = true;
        foreach (var job in jobs.ToArray()) Cancel(job);
    }

    void Schedule()
    {
        while (!stopping && jobs.Count(j => j.State != DownloadState.Queued) < Limit &&
            jobs.FirstOrDefault(j => j.State == DownloadState.Queued) is { } next)
        {
            next.State = DownloadState.Downloading;
            Started?.Invoke();
            _ = Run(next);
        }
        Changed?.Invoke();
    }

    async Task Run(DownloadJob job)
    {
        var progress = new Progress<TransferProgress>(p =>
        {
            if (!jobs.Contains(job)) return;
            job.Progress = p;
            if (p.Checking)
            {
                job.State = DownloadState.Checking;
                Changed?.Invoke();
            }
            Advanced?.Invoke(job);
        });
        DownloadResult result;
        try
        {
            result = await api.Download(job.Project, job.Build, job.Destination, progress, job.Stop.Token, job.Gate, job.Overwrite);
        }
        catch (OperationCanceledException) when (job.Stop.IsCancellationRequested)
        {
            Complete(job, DownloadState.Canceled);
            return;
        }
        catch (Exception ex)
        {
            var error = ex switch
            {
                InvalidDataException => "Integrity check failed. Destination unchanged.",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.Gone } => "Archive expired or unavailable.",
                OperationCanceledException => "Connection timed out. Retry to start a fresh download.",
                HttpRequestException => "Connection interrupted. Reconnect and retry from the beginning.",
                UnauthorizedAccessException => "Folder access denied.",
                IOException => "Transfer interrupted. Check space and filename conflicts, then retry.",
                _ => "Could not retrieve the build. Check Expo access and retry."
            };
            Complete(job, DownloadState.Failed, error: error);
            return;
        }
        Complete(job, DownloadState.Completed, result);
    }

    void Complete(DownloadJob job, DownloadState state, DownloadResult? result = null, string? error = null)
    {
        jobs.Remove(job);
        job.State = state;
        job.Stop.Dispose();
        var b = job.Build;
        var item = new DownloadRecord(job.Project, b.Id, b.PlatformName, b.AppVersion, b.AppBuildVersion,
            b.FileType!, job.Destination, DateTimeOffset.UtcNow, state, result, error, b.BuildProfile, job.Automatic);
        log.History.Insert(0, item);
        if (log.History.Count > 200) log.History.RemoveRange(200, log.History.Count - 200);
        Save();
        Finished?.Invoke(item);
        Schedule();
    }
}
