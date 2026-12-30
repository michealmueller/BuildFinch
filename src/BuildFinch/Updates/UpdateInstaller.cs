using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace BuildFinch;

sealed class UpdateInstaller(Func<ProcessStartInfo, bool>? launch = null, string? linuxExecutable = null,
    Func<UpdateAsset, string, CancellationToken, Task<PublisherStatus>>? inspect = null, DiagnosticLog? log = null)
{
    public PublisherStatus LastPublisher { get; private set; }

    public async Task<UpdateState> CheckPublisher(UpdateAsset asset, string folder, bool strict, CancellationToken ct)
    {
        LastPublisher = await (inspect ?? PublisherCheck.Inspect)(asset, UpdateClient.PackagePath(folder, asset), ct)
            .ConfigureAwait(false);
        return PublisherCheck.Allowed(LastPublisher, strict) ? UpdateState.Ready : UpdateState.PublisherBlocked;
    }

    // OS installers present their own consent UI and relaunch via the package hooks.
    internal static ProcessStartInfo NativeInstaller(string platform, string path, DiagnosticLog? log = null)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException();
        var start = new ProcessStartInfo { UseShellExecute = false };
        switch (platform)
        {
            case "win-x64" when path.EndsWith(".msi", StringComparison.Ordinal):
                start.FileName = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                start.ArgumentList.Add("/i");
                start.ArgumentList.Add(path);
                start.ArgumentList.Add("/norestart");
                if (log?.MsiPath("upgrade") is { } trace)
                {
                    start.ArgumentList.Add("/L*V");
                    start.ArgumentList.Add(trace);
                }
                break;
            case "osx-arm64" or "osx-x64" when path.EndsWith(".pkg", StringComparison.Ordinal):
                start.FileName = "/usr/bin/open";
                start.ArgumentList.Add(path);
                break;
            default: throw new InvalidDataException();
        }
        return start;
    }

    bool Start(ProcessStartInfo start)
    {
        if (launch != null) return launch(start);
        using var process = Process.Start(start);
        return process != null;
    }

    public async Task<UpdateState> Install(UpdateAsset asset, string folder, CancellationToken ct,
        bool strict = false, UpdateAsset? reinstall = null)
    {
        var path = UpdateClient.PackagePath(folder, asset);
        try
        {
            if (asset.Platform != UpdateClient.Platform) return UpdateState.Unsupported;
            using var file = File.OpenRead(path);
            if (!await UpdateClient.Matches(file, asset, ct).ConfigureAwait(false)) return UpdateState.IntegrityFailure;
            if (await CheckPublisher(asset, folder, strict, ct).ConfigureAwait(false) != UpdateState.Ready)
                return UpdateState.PublisherBlocked;
            ct.ThrowIfCancellationRequested();
            if (reinstall != null)
            {
                if (asset.Platform != "win-x64" || reinstall.Platform != asset.Platform ||
                    asset.Name != UpdateClient.PackageName(UpdateClient.PreviousRelease, "win-x64") ||
                    reinstall.Name != UpdateClient.PackageName(AppPreferences.Version, "win-x64")) return UpdateState.Untrusted;
                using var backup = File.OpenRead(UpdateClient.PackagePath(folder, reinstall));
                if (!await UpdateClient.Matches(backup, reinstall, ct).ConfigureAwait(false)) return UpdateState.IntegrityFailure;
                if (await CheckPublisher(reinstall, folder, strict, ct).ConfigureAwait(false) != UpdateState.Ready)
                    return UpdateState.PublisherBlocked;
                ct.ThrowIfCancellationRequested();
                return Start(WindowsRecovery(asset, reinstall, folder, log)) ? UpdateState.Installing : UpdateState.InstallFailed;
            }
            if (OperatingSystem.IsLinux())
                return await Task.Run(() => ReplaceLinux(file, linuxExecutable ?? Environment.ProcessPath!, ct), ct).ConfigureAwait(false);
            return Start(NativeInstaller(asset.Platform, path, log)) ? UpdateState.Installing : UpdateState.InstallFailed;
        }
        catch (OperationCanceledException) { return UpdateState.Canceled; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException)
        { return UpdateState.InstallFailed; }
    }

    internal static ProcessStartInfo WindowsRecovery(UpdateAsset previous, UpdateAsset current, string folder, DiagnosticLog? log = null)
    {
        using var reader = new StreamReader(typeof(UpdateInstaller).Assembly.GetManifestResourceStream("WindowsRollback")!);
        var start = PublisherCheck.PowerShell(reader.ReadToEnd());
        // No paths or other user values are interpolated into PowerShell source.
        start.Environment["BUILDFINCH_PARENT"] = Environment.ProcessId.ToString();
        start.Environment["BUILDFINCH_OLD"] = UpdateClient.PackagePath(folder, previous);
        start.Environment["BUILDFINCH_OLD_HASH"] = previous.Sha256;
        start.Environment["BUILDFINCH_CURRENT"] = UpdateClient.PackagePath(folder, current);
        start.Environment["BUILDFINCH_CURRENT_HASH"] = current.Sha256;
        start.Environment["BUILDFINCH_VERSION"] = AppPreferences.Version;
        foreach (var operation in new[] { "remove", "restore", "fallback" })
            start.Environment["BUILDFINCH_LOG_" + operation.ToUpperInvariant()] = log?.MsiPath(operation);
        return start;
    }

    static readonly string[] LinuxFiles = ["BuildFinch", "libSkiaSharp.so", "libHarfBuzzSharp.so", "BuildFinch-LICENSE.txt", "DnsClient-LICENSE.txt"];

    internal static void ExtractLinux(Stream archive, string folder, CancellationToken ct)
    {
        using var gzip = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new TarReader(gzip);
        var needed = new HashSet<string>(LinuxFiles);
        long remaining = 1024L * 1024 * 1024;
        while (reader.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(entry.Name);
            if (entry.Name != "BuildFinch/" + name || !needed.Remove(name) ||
                entry.EntryType != TarEntryType.RegularFile || entry.DataStream == null ||
                entry.Length <= 0 || (remaining -= entry.Length) < 0)
                throw new InvalidDataException();
            var target = Path.Combine(folder, name);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            entry.DataStream.CopyTo(output);
            if (OperatingSystem.IsLinux() && name == "BuildFinch")
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if (needed.Count != 0) throw new InvalidDataException();
    }

    internal UpdateState ReplaceLinux(Stream file, string executable, CancellationToken ct)
    {
        var current = new DirectoryInfo(Path.GetDirectoryName(executable)!);
        // Never replace a system directory, symlink or folder containing user files.
        if (current.Name != "BuildFinch" || current.Parent == null || current.LinkTarget != null ||
            Path.GetFileName(executable) != "BuildFinch" ||
            !current.GetFileSystemInfos().Select(f => f.Name).Order().SequenceEqual(LinuxFiles.Order()) ||
            current.GetFileSystemInfos().Any(f => f is not FileInfo || f.LinkTarget != null))
            return UpdateState.InstallFailed;

        var stage = current.FullName + ".new-" + Guid.NewGuid().ToString("N");
        var backup = current.FullName + ".previous-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            ExtractLinux(file, stage, ct);
            ct.ThrowIfCancellationRequested();
            Directory.Move(current.FullName, backup);
            bool started = false;
            try
            {
                Directory.Move(stage, current.FullName);
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = current.FullName };
                start.ArgumentList.Add("--after-update");
                start.ArgumentList.Add(Environment.ProcessId.ToString());
                started = Start(start);
                return started ? UpdateState.Installing : UpdateState.InstallFailed;
            }
            finally
            {
                if (!started)
                {
                    if (Directory.Exists(current.FullName)) Directory.Move(current.FullName, stage);
                    Directory.Move(backup, current.FullName);
                }
            }
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }
}
