using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BuildFinch;

// A null profile is an in-memory session. Windows Installer writes its own private
// traces. Only recognized outcomes from those traces enter the structured log.
sealed class DiagnosticLog
{
    internal const int DailyBytes = 128 * 1024, MsiBytes = 16 * 1024 * 1024;
    const int RecentLimit = 4096;
    static readonly Regex Owned = new(
        @"\A(?:events-[0-9]{8}|msi-(?:upgrade|remove|restore|fallback)-[0-9a-f]{32}(?:\.pending)?)\.log\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    readonly Queue<DiagnosticEntry> recent = new();
    readonly TimeProvider clock;
    readonly string? root;
    DateOnly lastCleanup;
    public string? Folder { get; }
    public BetterStack? Sharing { get; }
    public bool StorageWarning { get; private set; }

    public DiagnosticLog(string? profile = null, TimeProvider? time = null, BetterStack? sharing = null)
    {
        clock = time ?? TimeProvider.System;
        if (profile == null || PrivateSession.Enabled) return;
        Sharing = sharing;
        root = profile;
        Folder = Path.Combine(profile, "logs");
        try
        {
            Cleanup();
            foreach (var file in Files(profile).Where(IsEvents).OrderBy(f => f.Name))
                Load(file);
        }
        catch (Exception ex) when (StorageError(ex)) { StorageWarning = true; }
    }

    static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException;
    static bool IsEvents(FileInfo file) => file.Name.StartsWith("events-", StringComparison.Ordinal);
    static void Check(FileSystemInfo item)
    {
        item.Refresh();
        if (item.LinkTarget != null || item.Exists && item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Linked diagnostic storage.");
    }

    internal static IEnumerable<FileInfo> Files(string profile)
    {
        Check(new DirectoryInfo(profile));
        var directory = new DirectoryInfo(Path.Combine(profile, "logs"));
        Check(directory);
        if (!directory.Exists) yield break;
        foreach (var file in directory.EnumerateFiles("*.log"))
        {
            if (!Owned.IsMatch(file.Name)) continue;
            Check(file);
            yield return file;
        }
    }

    void EnsureDirectory()
    {
        Check(new DirectoryInfo(root!));
        Check(new DirectoryInfo(Folder!));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Folder!);
        else Directory.CreateDirectory(Folder!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    DateTimeOffset Today => new(clock.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);
    void Cleanup()
    {
        var oldest = Today.AddDays(-6);
        long budget = MsiBytes;
        foreach (var file in Files(root!).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (IsEvents(file))
            {
                if (!DateTime.TryParseExact(file.Name[7..15], "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day) || day < oldest.UtcDateTime || day > Today.UtcDateTime ||
                    file.Length > DailyBytes) file.Delete();
            }
            else if (file.LastWriteTimeUtc < oldest.UtcDateTime || file.Length > budget) file.Delete();
            else budget -= file.Length;
        }
        lastCleanup = DateOnly.FromDateTime(Today.UtcDateTime);
    }

    void Load(FileInfo file)
    {
        if (file.Length > DailyBytes) return;
        foreach (var line in File.ReadLines(file.FullName))
        {
            // Don't let edited or corrupted files inject free text into support exports.
            var parts = line.Split(' ');
            if (parts.Length != 3 || !DateTimeOffset.TryParseExact(parts[0], "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time) || time < Today.AddDays(-6) || time > clock.GetUtcNow() ||
                !Version.TryParse(parts[1], out var version) || version.Build < 0 || version.Revision >= 0 ||
                version.ToString() != parts[1] || !Enum.TryParse<DiagnosticCode>(parts[2], out var code) ||
                !Enum.IsDefined(code) || code.ToString() != parts[2]) continue;
            Remember(new(time, parts[1], code));
        }
    }

    void Remember(DiagnosticEntry entry)
    {
        if (recent.Count >= RecentLimit) recent.Dequeue();
        recent.Enqueue(entry);
    }

    public DiagnosticEntry[] Snapshot()
    {
        lock (recent)
        {
            var since = Today.AddDays(-6);
            return recent.Where(entry => entry.Time >= since).Reverse().OrderByDescending(entry => entry.Time).ToArray();
        }
    }

    public void Record(DiagnosticCode code) => Record(code, clock.GetUtcNow());

    void Record(DiagnosticCode code, DateTimeOffset at)
    {
        if (!Enum.IsDefined(code)) return;
        var entry = new DiagnosticEntry(at, AppPreferences.Version, code);
        lock (recent)
        {
            Remember(entry);
            Sharing?.Enqueue(entry);
            if (Folder == null) return;
            try
            {
                EnsureDirectory();
                if (DateOnly.FromDateTime(Today.UtcDateTime) != lastCleanup) Cleanup();
                var name = entry.Time.ToString("'events-'yyyyMMdd'.log'", CultureInfo.InvariantCulture);
                var file = new FileInfo(Path.Combine(Folder, name));
                Check(file);
                var line = FormattableString.Invariant($"{entry.Time:O} {entry.Version} {entry.Code}\n");
                if (file.Exists && file.Length + Encoding.UTF8.GetByteCount(line) > DailyBytes) file.Delete();
                File.AppendAllText(file.FullName, line);
            }
            catch (Exception ex) when (StorageError(ex)) { StorageWarning = true; }
        }
    }

    public void Clear()
    {
        lock (recent)
        {
            recent.Clear();
            Sharing?.DiscardPending();
            if (root != null)
                foreach (var file in Files(root)) file.Delete();
        }
    }

    public string? MsiPath(string operation)
    {
        if (Folder == null || operation is not ("upgrade" or "remove" or "restore" or "fallback")) return null;
        try
        {
            lock (recent)
            {
                EnsureDirectory();
                Cleanup();
                var path = Path.Combine(Folder, $"msi-{operation}-{Guid.NewGuid():N}.pending.log");
                using var probe = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                return path;
            }
        }
        catch (Exception ex) when (StorageError(ex)) { StorageWarning = true; return null; }
    }

    public void ReadInstallerResults()
    {
        if (root == null) return;
        try
        {
            foreach (var file in Files(root).Where(f => f.Name.EndsWith(".pending.log", StringComparison.Ordinal)))
            {
                if (file.Length > MsiBytes) continue;
                try
                {
                    // The installer can still be writing when it relaunches BuildFinch.
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
                    using var reader = new StreamReader(stream);
                    var events = new HashSet<DiagnosticCode>();
                    while (reader.ReadLine() is { } line)
                    {
                        if (line.Contains("Note: 1: 2803") || line.Contains("Error 2803") || line.Contains("error code is 2803"))
                            events.Add(DiagnosticCode.MsiDialogMissing);
                        if (line.Contains("Return value 3.")) events.Add(DiagnosticCode.MsiFailed);
                        const string marker = "MainEngineThread is returning ";
                        int index = line.IndexOf(marker, StringComparison.Ordinal);
                        if (index >= 0 && int.TryParse(line.AsSpan(index + marker.Length), out var exit))
                            events.Add(exit switch
                            {
                                0 => DiagnosticCode.MsiSuccess, 1602 => DiagnosticCode.MsiCanceled,
                                3010 => DiagnosticCode.MsiReboot, _ => DiagnosticCode.MsiFailed
                            });
                    }
                    stream.Close();
                    var at = file.LastWriteTimeUtc;
                    lock (recent)
                    {
                        file.MoveTo(Path.Combine(Folder!, file.Name.Replace(".pending.log", ".log", StringComparison.Ordinal)));
                        if (at >= Today.AddDays(-6) && at <= clock.GetUtcNow())
                            foreach (var code in events) Record(code, at);
                    }
                }
                catch (IOException) { /* Retry locked files on the next refresh. */ }
            }
        }
        catch (Exception ex) when (StorageError(ex)) { StorageWarning = true; }
    }
}
