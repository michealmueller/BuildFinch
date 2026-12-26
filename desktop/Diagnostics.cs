namespace QuantumOps;

// This bounded session log accepts only predefined outcomes. Never store exception
// text, server responses, identifiers, addresses, or filenames in a support report.
sealed class Diagnostics
{
    readonly Queue<string> recent = new();

    void Record(string outcome)
    {
        if (recent.Count == 12) recent.Dequeue();
        recent.Enqueue($"{DateTimeOffset.UtcNow:HH:mm:ss}   {outcome}");
    }

    public void Connection(Exception? failure = null, bool cached = false) => Record(failure switch
    {
        null => cached ? "Expo · offline catalog" : "Build list loaded",
        _ when ExpoFailure.Denied(failure) => "Expo · access denied",
        OperationCanceledException => "Expo · timeout",
        System.Text.Json.JsonException or InvalidDataException => "Expo · invalid response",
        _ => "Expo · connection failed"
    });

    public void DownloadStartFailed() => Record("Download · cannot open save location");
    public void Update(UpdateState state) => Record($"Updates · {state}");
    public void Download(DownloadRecord entry) => Record("Download · " + (entry.State switch
    {
        DownloadState.Completed => "verified",
        DownloadState.Canceled => "canceled",
        _ => entry.Error switch
        {
            "Integrity check failed. Destination unchanged." => "integrity check failed",
            "Archive expired or unavailable." => "archive unavailable",
            "Connection timed out." => "timeout",
            "Folder access denied." => "folder access denied",
            "Transfer interrupted or disk write failed." => "transfer or storage failure",
            _ => "failed"
        }
    }));

    public string Report() => string.Join(Environment.NewLine, recent.Reverse());
}
