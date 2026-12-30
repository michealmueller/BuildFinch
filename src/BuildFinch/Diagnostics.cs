namespace BuildFinch;

// Keep the short session report separate from persistent diagnostic history.
sealed class Diagnostics(DiagnosticLog? history = null)
{
    readonly Queue<string> recent = new();
    public DiagnosticLog History { get; } = history ?? new();

    public void Clear()
    {
        recent.Clear();
        History.Clear();
    }

    void Record(DiagnosticCode code, string? summary = null)
    {
        History.Record(code);
        var message = LogMessage.For(code);
        summary ??= code == DiagnosticCode.BuildsLoaded ? message.Text : $"{message.Area} · {message.Text}";
        if (recent.Count == 12) recent.Dequeue();
        recent.Enqueue($"{DateTimeOffset.UtcNow:HH:mm:ss}   {summary}");
    }

    public void Connection(Exception? failure = null, bool cached = false) => Record(failure switch
    {
        null => cached ? DiagnosticCode.OfflineCatalog : DiagnosticCode.BuildsLoaded,
        _ when ExpoFailure.Denied(failure) => DiagnosticCode.AccessDenied,
        OperationCanceledException => DiagnosticCode.Timeout,
        System.Text.Json.JsonException or InvalidDataException => DiagnosticCode.InvalidResponse,
        _ => DiagnosticCode.ConnectionFailed
    });

    public void DownloadStartFailed() => Record(DiagnosticCode.DestinationUnavailable);
    public void Update(UpdateState state) => Record(state switch
    {
        UpdateState.Checking => DiagnosticCode.CheckUpdates,
        UpdateState.Available => DiagnosticCode.UpdateAvailable,
        UpdateState.Current => DiagnosticCode.Current,
        UpdateState.Timeout => DiagnosticCode.UpdateTimeout,
        UpdateState.Untrusted => DiagnosticCode.ReleaseRejected,
        UpdateState.Invalid => DiagnosticCode.UpdateInvalid,
        UpdateState.Offline => DiagnosticCode.UpdateOffline,
        UpdateState.Unsupported => DiagnosticCode.UpdateUnsupported,
        UpdateState.RateLimited => DiagnosticCode.UpdateRateLimited,
        UpdateState.Downloading => DiagnosticCode.DownloadUpdate,
        UpdateState.Ready => DiagnosticCode.UpdateVerified,
        UpdateState.Canceled => DiagnosticCode.UpdateCanceled,
        UpdateState.Interrupted => DiagnosticCode.UpdateInterrupted,
        UpdateState.IntegrityFailure => DiagnosticCode.UpdateIntegrityFailure,
        UpdateState.Installing => DiagnosticCode.InstallStarted,
        UpdateState.InstallFailed => DiagnosticCode.InstallFailed,
        UpdateState.Installed => DiagnosticCode.Installed,
        UpdateState.PublisherBlocked => DiagnosticCode.PublisherBlocked,
        UpdateState.Skipped => DiagnosticCode.Skipped,
        UpdateState.Deferred => DiagnosticCode.Deferred,
        _ => DiagnosticCode.UpdateUnavailable
    }, $"Updates · {state}");

    public void Download(DownloadRecord entry) => Record(entry.State switch
    {
        DownloadState.Completed => DiagnosticCode.Verified,
        DownloadState.Canceled => DiagnosticCode.Canceled,
        _ => entry.Error switch
        {
            "Integrity check failed. Destination unchanged." => DiagnosticCode.IntegrityFailure,
            "Archive expired or unavailable." => DiagnosticCode.ArchiveUnavailable,
            "Connection timed out." => DiagnosticCode.TransferTimeout,
            "Folder access denied." => DiagnosticCode.FolderDenied,
            "Transfer interrupted or disk write failed." => DiagnosticCode.TransferInterrupted,
            _ => DiagnosticCode.DownloadFailed
        }
    });

    public string Report() => string.Join(Environment.NewLine, recent.Reverse());
}
