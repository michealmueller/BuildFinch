namespace BuildFinch;

enum UpdateEvent { FirstLaunch, Installed, Ready, Interrupted, Rejected, InstallFailed, RollbackStarted,
    RollbackFailed, Restored, Reinstalled, Canceled }

record UpdateEntry(string Version, UpdateEvent Event, DateTimeOffset Time)
{
    public string Description => Event switch
    {
        UpdateEvent.FirstLaunch => "First launch recorded",
        UpdateEvent.InstallFailed => "Installation failed or canceled",
        UpdateEvent.Ready => "Verified and ready",
        UpdateEvent.RollbackStarted => "Rollback requested",
        UpdateEvent.RollbackFailed => "Rollback incomplete",
        UpdateEvent.Reinstalled => "Current release restored",
        _ => Event.ToString()
    };
}

record UpdatePolicy([property: System.Text.Json.Serialization.JsonRequired] bool RequirePublisher);
record JournalData(string? Running, string? Notified, UpdateEntry[] Entries);

// Separate from the legacy handoff file so going back to 3.4 does not erase the journal or policy.
sealed class UpdateJournal
{
    readonly LocalFile<JournalData> file;
    readonly LocalFile<UpdatePolicy> policy;
    JournalData data;
    public const int Limit = 50;
    public IReadOnlyList<UpdateEntry> Entries => data.Entries;
    public bool Strict { get; private set; }
    public string? Warning => policy.Warning ?? file.Warning;
    static bool Valid(string? text) => Version.TryParse(text, out var version) &&
        version.Build >= 0 && version.Revision < 0 && version.ToString() == text;

    readonly DiagnosticLog? log;
    public UpdateJournal(string folder, DiagnosticLog? log = null)
    {
        this.log = log;
        file = new(folder, "update-journal.json");
        policy = new(folder, "update-policy.json");
        Strict = policy.Read()?.RequirePublisher ?? (policy.Warning != null || File.Exists(Path.Combine(folder, "update-policy.json")));
        var saved = file.Read();
        var entries = saved?.Entries?.Where(e => e != null && Valid(e.Version) && Enum.IsDefined(e.Event))
            .Take(Limit).ToArray() ?? [];
        data = new(Valid(saved?.Running) ? saved!.Running : null, Valid(saved?.Notified) ? saved!.Notified : null, entries);
    }

    public bool SetStrict(bool value)
    {
        if (!policy.Save(new(value))) return false;
        Strict = value;
        return true;
    }

    public void Observe(string running, UpdateHistory history, string folder)
    {
        if (!Valid(running)) return;
        var recovery = history.Recovery(Version.Parse(running));
        if (data.Running != running || recovery == UpdateState.Installed)
        {
            var first = data.Running == null && recovery != UpdateState.Installed;
            data = data with { Running = running };
            Record(running, first ? UpdateEvent.FirstLaunch : UpdateEvent.Installed);
        }
        if (recovery == UpdateState.InstallFailed) Record(history.Pending, UpdateEvent.InstallFailed);
        if (recovery == UpdateState.Interrupted) Record(history.Incomplete, UpdateEvent.Interrupted);
        var marker = Path.Combine(folder, "updates", "rollback-result.txt");
        try
        {
            if (new FileInfo(marker) is not { Exists: true, Length: <= 40, LinkTarget: null }) return;
            var result = File.ReadAllText(marker);
            if (result == "Restored") Record(history.Pending ?? UpdateClient.PreviousRelease, UpdateEvent.Restored);
            else Record(running, result == "Reinstalled" ? UpdateEvent.Reinstalled : UpdateEvent.RollbackFailed);
            if (file.Warning == null) File.Delete(marker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public bool Record(string? version, UpdateEvent kind)
    {
        if (!Valid(version)) return false;
        var notify = kind == UpdateEvent.Ready && version != data.Notified;
        if (!notify && data.Entries.FirstOrDefault() is { } last && last.Version == version && last.Event == kind) return false;
        var entry = new UpdateEntry(version!, kind, DateTimeOffset.UtcNow);
        switch (kind)
        {
            case UpdateEvent.RollbackStarted: log?.Record(DiagnosticCode.RollbackStarted); break;
            case UpdateEvent.RollbackFailed: log?.Record(DiagnosticCode.RollbackFailed); break;
            case UpdateEvent.Restored: log?.Record(DiagnosticCode.RollbackRestored); break;
            case UpdateEvent.Reinstalled: log?.Record(DiagnosticCode.Reinstalled); break;
        }
        data = data with { Entries = [entry, .. data.Entries.Take(Limit - 1)], Notified = notify ? version : data.Notified };
        file.Save(data);
        return notify;
    }
}
