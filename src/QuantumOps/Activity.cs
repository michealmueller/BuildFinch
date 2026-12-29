using System.Text.Json;

namespace QuantumOps;

record AlertRule(string Event, string Platform, string Environment)
{
    public const string Any = "Any event", AnyPlatform = "Any platform", AnyEnvironment = "Any environment";
    public const string Automatic = "Automatic download completed";
    public const string New = "New build", Finished = "Build completed", Failed = "Build failed",
        Downloaded = "Download completed", DownloadFailed = "Download failed", Expiring = "Favorite expiring";
    public static readonly string[] Events = [Any, New, Finished, Failed, Downloaded, DownloadFailed, Expiring, Automatic];
    public static readonly string[] Platforms = [AnyPlatform, "Android", "iOS"];
    public static readonly string[] Environments = [AnyEnvironment, .. AlertSettings.Environments];

    internal bool Valid => Events.Contains(Event) && Platforms.Contains(Platform) && Environments.Contains(Environment);
    public bool Matches(string kind, Build build) =>
        (Event == Any || Event == kind) && (Platform == AnyPlatform || Platform == build.PlatformName)
        && (Environment == AnyEnvironment || Environment == build.EnvironmentName);
}

record AlertSettings(int Seconds = 300, bool Desktop = true, bool NewBuilds = true,
    bool Finished = true, bool Failed = true, bool Downloads = true, string[]? Muted = null, AlertRule[]? Rules = null,
    bool Expiring = true)
{
    public static readonly int[] Intervals = [0, 30, 60, 120, 300];
    public static readonly string[] Environments = ["Production", "Preview", "Development", "Staging", "Other"];
    internal bool Custom => Rules is { Length: > 0 };
    internal bool ValidRules => Rules == null || Rules.All(r => r is { Valid: true }) && Rules.Distinct().Count() == Rules.Length;
    public bool Allows(string kind, Build build) => Custom
        ? Rules!.Any(r => r.Matches(kind, build))
        : Includes(build.EnvironmentName) && kind switch
        {
            AlertRule.New => NewBuilds,
            AlertRule.Finished => Finished,
            AlertRule.Failed => Failed,
            AlertRule.Expiring => Expiring,
            AlertRule.Downloaded or AlertRule.DownloadFailed => Downloads,
            _ => false
        };
    public bool Includes(string environment) => Muted?.Contains(environment) != true;
}

sealed class AlertPreferences
{
    readonly string file;
    public AlertSettings Value { get; private set; } = new();
    public string? Warning { get; private set; }

    public AlertPreferences(string? filename = null)
    {
        file = filename ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QuantumOps", "notifications.json");
        if (PrivateSession.Enabled || !File.Exists(file)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<AlertSettings>(File.ReadAllText(file));
            if (saved == null || !saved.ValidRules || !AlertSettings.Intervals.Contains(saved.Seconds)) throw new JsonException();
            Value = saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning = "Settings unreadable. Using defaults until you change a setting.";
        }
    }

    public void Save(AlertSettings next)
    {
        if (!AlertSettings.Intervals.Contains(next.Seconds)) throw new ArgumentOutOfRangeException(nameof(next));
        if (!next.ValidRules) throw new ArgumentException("Invalid notification rules.");
        Value = next;
        if (PrivateSession.Enabled) return;
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(next));
                File.Move(temp, file, true);
                Warning = null;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warning = "Settings could not be saved. Changes apply to this session.";
        }
    }
}

record ActivityItem(string Title, string Description, DateTimeOffset Time, bool Failure = false, string? BuildId = null);
record ActivityHistory(string Project, ActivityItem[] Items, int Unread, Dictionary<string, DateTimeOffset> Warned);

sealed class ActivityFeed(string? folder = null)
{
    readonly LocalFile<ActivityHistory>? history = folder == null ? null : new(folder, "activity.json");
    readonly Dictionary<string, DateTimeOffset> warned = [];
    public string? Warning => history?.Warning;
    readonly Dictionary<string, string> seen = [];
    readonly List<ActivityItem> items = [];
    string? scope;
    DateTimeOffset newest = DateTimeOffset.MinValue;
    public IReadOnlyList<ActivityItem> Items => items;
    public int Unread { get; private set; }
    public void MarkRead()
    {
        if (Unread == 0) return;
        Unread = 0;
        Save();
    }
    public void Clear() { items.Clear(); Unread = 0; Save(); }
    public void ForgetHistory() { items.Clear(); Unread = 0; warned.Clear(); }
    void Save()
    {
        if (scope != null) history?.Save(new(scope, items.ToArray(), Unread, warned));
    }

    void Restore(string project)
    {
        items.Clear();
        warned.Clear();
        Unread = 0;
        if (history?.Read() is not { Items: not null, Warned: not null } data || data.Project != project) return;
        items.AddRange(data.Items.Where(i => i is { Title: not null, Description: not null }).Take(50));
        Unread = Math.Clamp(data.Unread, 0, items.Count);
        foreach (var (id, end) in data.Warned)
            if (end > DateTimeOffset.UtcNow) warned[id] = end;
    }

    public List<ActivityItem> Expiring(IEnumerable<Build> favorites, AlertSettings settings)
    {
        List<ActivityItem> batch = [];
        foreach (var b in favorites)
        {
            if (!b.ExpiringSoon || b.ExpirationDate is not { } end || warned.GetValueOrDefault(b.Id) == end ||
                !settings.Allows(AlertRule.Expiring, b)) continue;
            warned[b.Id] = end;
            var text = $"{b.PlatformName} {b.AppVersion} ({b.AppBuildVersion}) · {b.EnvironmentName} · Expires {end.LocalDateTime:g}";
            batch.Add(Add(new(AlertRule.Expiring, text, DateTimeOffset.Now, BuildId: b.Id)));
        }
        if (batch.Count > 0) Save();
        return batch;
    }

    public static bool Running(string status) => status is "NEW" or "IN_QUEUE" or "IN_PROGRESS" or "PENDING_CANCEL";
    int pendingIndex;
    internal int TrackedCount => seen.Count;
    internal bool IsUnseen(Build build) => build.CreatedAt >= newest && !seen.ContainsKey(build.Id);

    // Keep polling work bounded, rotating past builds that can no longer be resolved.
    public bool WasRunning(string id) => seen.TryGetValue(id, out var status) && Running(status);
    public string[] PendingOutside(IEnumerable<string> current)
    {
        var missing = seen.Where(pair => Running(pair.Value)).Select(pair => pair.Key).Except(current).ToArray();
        if (missing.Length <= 4) return missing;
        pendingIndex %= missing.Length;
        var next = missing.Concat(missing).Skip(pendingIndex).Take(4).ToArray();
        pendingIndex = (pendingIndex + 4) % missing.Length;
        return next;
    }

    // Seed silently at startup and on project changes. Browsing older pages
    // records their state without treating old builds as newly created.
    public List<ActivityItem> Observe(string project, IEnumerable<Build> snapshot, bool append, AlertSettings settings)
    {
        bool initial = scope != project;
        if (initial)
        {
            scope = project;
            seen.Clear();
            pendingIndex = 0;
            Restore(project);
            newest = DateTimeOffset.MinValue;
        }
        // Only pending builds and ties at the newest timestamp need an ID across polls.
        // Older completed rows cannot trigger a new-build alert after this watermark.
        var previousNewest = newest;
        var rows = snapshot.DistinctBy(b => b.Id).OrderBy(b => b.CreatedAt).ToArray();
        if (rows.Length > 0 && rows[^1].CreatedAt > newest) newest = rows[^1].CreatedAt;
        List<ActivityItem> batch = [];
        foreach (var b in rows)
        {
            seen.TryGetValue(b.Id, out var previous);
            if (append && previous != null) continue;
            seen[b.Id] = b.Status;
            if (!Running(b.Status) && b.CreatedAt < newest) seen.Remove(b.Id);
            if (initial || append || previous == b.Status) continue;
            var isNew = previous == null && b.CreatedAt >= previousNewest;
            var transition = previous != null && Running(previous);
            // A build can start and finish between polls. Completion rules must still see it.
            var kind = b.Status switch
            {
                "ERRORED" when isNew || transition => AlertRule.Failed,
                "FINISHED" when transition || isNew && settings.Custom => AlertRule.Finished,
                "FINISHED" when isNew => AlertRule.New,
                _ when isNew && Running(b.Status) => AlertRule.New,
                _ => null
            };
            if (kind == null || !settings.Allows(kind, b)) continue;
            var title = kind switch
            {
                AlertRule.Finished => "Build finished",
                AlertRule.New when b.Status == "FINISHED" => "New build available",
                _ => kind
            };
            var description = $"{b.EnvironmentName}  ·  {b.PlatformName}  {b.AppVersion ?? "—"} ({b.AppBuildVersion ?? "—"})  ·  {b.StatusName}";
            batch.Add(Add(new(title, description, DateTimeOffset.Now, b.Status == "ERRORED", b.Id)));
        }
        if (newest > previousNewest)
        {
            var latest = rows.Where(b => b.CreatedAt == newest).Select(b => b.Id).ToHashSet();
            foreach (var (id, status) in seen)
                if (!Running(status) && !latest.Contains(id)) seen.Remove(id);
        }
        if (batch.Count > 0) Save();
        return batch;
    }

    public ActivityItem? Download(DownloadRecord record, AlertSettings settings)
    {
        if (record.State is not (DownloadState.Completed or DownloadState.Failed)) return null;
        var failed = record.State == DownloadState.Failed;
        var auto = record.Automatic && !failed;
        if (!settings.Allows(failed ? AlertRule.DownloadFailed : AlertRule.Downloaded, record.RetryBuild())
            && !(auto && settings.Allows(AlertRule.Automatic, record.RetryBuild()))) return null;
        var description = $"{record.Platform}  {record.Version} ({record.Number})  ·  {record.FileType.ToUpperInvariant()}";
        var item = Add(new(failed ? "Download failed" : auto ? AlertRule.Automatic : "Download complete", description, record.Finished, failed, record.BuildId));
        Save();
        return item;
    }

    public void RecordBudgets(IReadOnlyList<ActivityItem> alerts)
    {
        if (alerts.Count == 0) return;
        foreach (var alert in alerts) Add(alert);
        Save();
    }

    ActivityItem Add(ActivityItem item)
    {
        items.Insert(0, item);
        if (items.Count > 50) items.RemoveAt(50);
        Unread = Math.Min(Unread + 1, 50);
        return item;
    }
}

record DashboardSnapshot(int Total, int Finished, int Failed, Build[] Active, Build[] Latest, Build[] Errors)
{
    public static DashboardSnapshot From(IEnumerable<Build> builds)
    {
        var all = builds.DistinctBy(b => b.Id).OrderByDescending(b => b.CreatedAt).ToArray();
        var successful = all.Where(b => b.Status == "FINISHED").ToArray();
        var errors = all.Where(b => b.Status == "ERRORED").ToArray();
        var latest = successful.Where(b => b.Available)
            .DistinctBy(b => (b.EnvironmentName, b.Platform, b.FileType)).ToArray();
        return new(all.Length, successful.Length, errors.Length,
            all.Where(b => ActivityFeed.Running(b.Status)).ToArray(), latest, errors.Take(4).ToArray());
    }
}
