using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

sealed class UpdateFixture : IDisposable
{
    public readonly DirectoryInfo Dir = Directory.CreateTempSubdirectory();
    public readonly ECDsa Signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public byte[] Bytes = [1, 2, 3, 4];
    public string Version = NextVersion();
    public static string NextVersion(int increment = 1)
    {
        var current = System.Version.Parse(AppPreferences.Version);
        return $"{current.Major}.{current.Minor}.{current.Build + increment}";
    }
    public string Platform = UpdateClient.Platform;
    public string Notes = "Fixes for project switching";
    public bool Draft, Preview, IncludeLegacyStoreAsset;
    public bool RecoveryRequests;
    public string? Redirect, Omit;
    public int Checks, Downloads;
    public Func<HttpResponseMessage>? Payload;
    public Func<byte[], byte[]>? ChangeSignature, ChangeManifest;
    public Func<UpdateAsset, UpdateAsset>? BeforeSigning;
    public string FileName => $"BuildFinch-{Version}-{Platform}." + (Platform.StartsWith("win") ? "msi" :
        Platform.StartsWith("osx") ? "pkg" : "tar.gz");
    public UpdateAsset Asset => new(Platform, FileName, Bytes.Length, Convert.ToHexString(SHA256.HashData(Bytes)));
    public UpdateClient Client() => new(new Handler(Respond), Signer.ExportSubjectPublicKeyInfo())
        { LastIncompatibleRelease = new(0, 0, 0) };

    HttpResponseMessage Respond(HttpRequestMessage request)
    {
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.NotEmpty(request.Headers.UserAgent);
        Assert.Equal(HttpMethod.Get, request.Method);
        var uri = request.RequestUri!;
        if (uri.AbsoluteUri == UpdateClient.Latest)
        {
            Checks++;
            var names = new List<string> { "updates.json", "updates.json.sig", FileName };
            if (IncludeLegacyStoreAsset) names.Add($"BuildFinch-{Version}-win-x64.msix");
            var assets = names.Where(n => n != Omit)
                .Select(name => new { name, browser_download_url = "https://untrusted.invalid/evil" });
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                { tag_name = Version, draft = Draft, prerelease = Preview, body = Notes, assets }) };
        }
        var requested = RecoveryRequests ? uri.Segments[^2].TrimEnd('/') : Version;
        if (RecoveryRequests) Assert.Contains(requested, new[] { UpdateClient.PreviousRelease, AppPreferences.Version });
        var asset = Asset with { Name = RecoveryRequests ? UpdateClient.PackageName(requested, Platform) : FileName };
        if (uri.Host == "github.com")
        {
            Assert.StartsWith(UpdateClient.Downloads + requested + "/", uri.AbsoluteUri);
            if (Redirect != null)
                return new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(Redirect + uri.AbsolutePath) } };
        }
        else Assert.Equal("release-assets.githubusercontent.com", uri.Host);
        var signed = JsonSerializer.SerializeToUtf8Bytes(new { product = "BuildFinch", version = requested,
            targets = new[] { Platform }, files = new[] { BeforeSigning?.Invoke(asset) ?? asset } }, JsonSerializerOptions.Web);
        static HttpResponseMessage Binary(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        var name = Path.GetFileName(uri.AbsolutePath);
        if (name == "updates.json") return Binary(ChangeManifest?.Invoke(signed) ?? signed);
        if (name == "updates.json.sig")
        {
            var signature = Signer.SignData(signed, HashAlgorithmName.SHA256);
            return Binary(ChangeSignature?.Invoke(signature) ?? signature);
        }
        Assert.Equal(asset.Name, name);
        Downloads++;
        return Payload?.Invoke() ?? Binary(Bytes);
    }

    public void Dispose() { Signer.Dispose(); Dir.Delete(true); }

    public static readonly string[] Files = ["BuildFinch", "libSkiaSharp.so", "libHarfBuzzSharp.so", "BuildFinch-LICENSE.txt", "DnsClient-LICENSE.txt"];
    public static byte[] Archive(string? extra = null)
    {
        using var result = new MemoryStream();
        using (var gzip = new GZipStream(result, CompressionLevel.Fastest, true))
        using (var tar = new TarWriter(gzip))
            foreach (var name in extra == null ? Files : Files.Append(extra))
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "BuildFinch/" + name)
                    { DataStream = new MemoryStream([4, 5, 6]) });
        return result.ToArray();
    }

    public string LinuxApp()
    {
        var path = Dir.CreateSubdirectory("BuildFinch").FullName;
        foreach (var name in Files) File.WriteAllText(Path.Combine(path, name), "previous");
        return Path.Combine(path, "BuildFinch");
    }
}

public class AutomaticUpdateTests
{
    sealed class ProgressSink(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("osx-arm64")]
    [InlineData("osx-x64")]
    public async Task StableReleaseUsesPinnedEndpointSignedTargetAndPlainNotes(string platform)
    {
        using var f = new UpdateFixture { Platform = platform, Redirect = "https://release-assets.githubusercontent.com",
            Notes = "[link](https://untrusted.invalid) " + new string('a', 7000) };
        using var client = f.Client();
        var result = await client.Check("GitHub", platform, TestContext.Current.CancellationToken);
        Assert.Equal(UpdateState.Available, result.State);
        Assert.Equal(f.Asset, result.Asset);
        Assert.Equal(UpdateClient.Downloads + f.Version + "/" + f.FileName, result.Package!.AbsoluteUri);
        Assert.StartsWith("[link]", result.Notes);
        Assert.InRange(result.Notes!.Length, 1, 4097);
        Assert.Equal(0, f.Downloads);
        Assert.Equal(UpdateState.Unsupported,
            (await client.Check("GitHub", "linux-arm64", TestContext.Current.CancellationToken)).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsUpdaterRequiresTheStandaloneMsi(bool includeLegacyStoreAsset)
    {
        using var f = new UpdateFixture { Platform = "win-x64", IncludeLegacyStoreAsset = includeLegacyStoreAsset };
        using var client = f.Client();
        var release = await client.Check(UpdateClient.GitHub, f.Platform, TestContext.Current.CancellationToken);
        Assert.Equal(UpdateState.Available, release.State);
        Assert.EndsWith("-win-x64.msi", release.Package!.AbsoluteUri);
        f.Omit = f.FileName;
        var missing = await client.Check(UpdateClient.GitHub, f.Platform, TestContext.Current.CancellationToken);
        Assert.Equal(UpdateState.Untrusted, missing.State);
        Assert.Null(missing.Package);
    }

    [Theory]
    [InlineData("3.9.5", "osx-x64", "BuildFinch-3.9.5-osx-x64.pkg")]
    [InlineData("3.10.0", "win-x64", "BuildFinch-3.10.0-win-x64.msi")]
    [InlineData("3.10.1", "win-x64", "BuildFinch-3.10.1-win-x64.msi")]
    [InlineData("3.11.0", "linux-x64", "BuildFinch-3.11.0-linux-x64.tar.gz")]
    public void PackageNamesFollowTheReleaseVersion(string version, string platform, string expected) =>
        Assert.Equal(expected, UpdateClient.PackageName(version, platform));

    [Theory]
    [InlineData("legacy-name", "Untrusted")]
    [InlineData("current", "Current")]
    [InlineData("older", "Current")]
    [InlineData("preview", "Invalid")]
    [InlineData("draft", "Invalid")]
    [InlineData("malformed", "Invalid")]
    [InlineData("missing", "Untrusted")]
    [InlineData("unsigned", "Untrusted")]
    [InlineData("tampered", "Untrusted")]
    [InlineData("wrong-key", "Untrusted")]
    [InlineData("path", "Untrusted")]
    [InlineData("digest", "Untrusted")]
    [InlineData("size", "Untrusted")]
    [InlineData("host", "Invalid")]
    [InlineData("insecure", "Invalid")]
    public async Task InvalidOrStaleReleasesCannotOfferAnInstaller(string scenario, string expected)
    {
        using var f = new UpdateFixture();
        switch (scenario)
        {
            case "current": f.Version = AppPreferences.Version; break;
            case "older": f.Version = "3.3.2"; break;
            case "preview": f.Preview = true; break;
            case "draft": f.Draft = true; break;
            case "malformed": f.Version = "3.5.0-beta"; break;
            case "missing": f.Omit = f.FileName; break;
            case "unsigned": f.Omit = "updates.json.sig"; break;
            case "tampered": f.ChangeManifest = data => [..data, 32]; break;
            case "wrong-key": f.ChangeSignature = _ => new byte[64]; break;
            case "legacy-name": f.BeforeSigning = a => a with { Name = a.Name.Replace("BuildFinch-", "OtherApp-") }; break;
            case "path": f.BeforeSigning = a => a with { Name = "../pwn.exe" }; break;
            case "digest": f.BeforeSigning = a => a with { Sha256 = "bad" }; break;
            case "size": f.BeforeSigning = a => a with { Size = long.MaxValue }; break;
            case "host": f.Redirect = "https://release-assets.githubusercontent.com.example.org"; break;
            case "insecure": f.Redirect = "http://release-assets.githubusercontent.com"; break;
        }
        using var client = f.Client();
        var result = await client.Check("GitHub", f.Platform, TestContext.Current.CancellationToken);
        Assert.Equal(expected, result.State.ToString());
        Assert.Null(result.Asset);
        Assert.Null(result.Package);
        Assert.Equal(0, f.Downloads);
    }

    [Theory]
    [InlineData(403, "RateLimited")]
    [InlineData(429, "RateLimited")]
    [InlineData(500, "Offline")]
    [InlineData(302, "Invalid")]
    public async Task MetadataErrorsDoNotExposeResponseContent(int code, string outcome)
    {
        using var client = new UpdateClient(new Handler(_ => new((HttpStatusCode)code) { Content = new StringContent("private") }));
        var result = await client.Check("GitHub", UpdateClient.Platform, TestContext.Current.CancellationToken);
        Assert.Equal(outcome, result.State.ToString());
        Assert.DoesNotContain("private", result.Message);
    }

    [Theory]
    [InlineData("offline", "Interrupted")]
    [InlineData("corrupt", "IntegrityFailure")]
    [InlineData("short", "IntegrityFailure")]
    [InlineData("canceled", "Canceled")]
    public async Task FailedTransferRemovesPartialAndRetryVerifiesTheDiskCopy(string mode, string expected)
    {
        var token = TestContext.Current.CancellationToken;
        using var f = new UpdateFixture { Redirect = "https://release-assets.githubusercontent.com" };
        using var client = f.Client();
        var result = await client.Check("GitHub", f.Platform, token);
        using var stop = new CancellationTokenSource();
        if (mode != "canceled") f.Payload = () => mode == "offline" ? throw new HttpRequestException() :
            new(HttpStatusCode.OK) { Content = new ByteArrayContent(mode == "corrupt" ? [4, 3, 2, 1] : [1]) };
        var folder = f.Dir.FullName;
        var target = UpdateClient.PackagePath(folder, result.Asset!);
        var failed = await client.DownloadUpdate(result, folder, new ProgressSink(_ =>
        {
            if (mode == "canceled") stop.Cancel();
        }), stop.Token);
        Assert.Equal(expected, failed.ToString());
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
        f.Payload = null;
        long progress = 0;
        var report = new ProgressSink(bytes => progress = bytes);
        File.WriteAllText(target + ".part", "interrupted");
        Assert.Equal(UpdateState.Ready, await client.DownloadUpdate(result, folder, report, token));
        Assert.Equal(f.Bytes.Length, progress);
        Assert.Equal(f.Bytes, File.ReadAllBytes(target));
        Assert.Equal(UpdateState.Ready, await client.DownloadUpdate(result, folder, report, token));
        Assert.Equal(2, f.Downloads);
        File.WriteAllBytes(target, [4, 3, 2, 1]);
        var installer = new UpdateInstaller(_ => throw new Exception("Do not execute modified files"));
        Assert.Equal(UpdateState.IntegrityFailure, await installer.Install(f.Asset, folder, token));
    }

    [Theory]
    [InlineData("win-x64", "msi", "msiexec.exe")]
    [InlineData("osx-x64", "pkg", "open")]
    [InlineData("osx-arm64", "pkg", "open")]
    public void OnlyNativeInstallersReceiveTheExactLocalPath(string platform, string extension, string tool)
    {
        var path = Path.Combine(Path.GetTempPath(), $"file with spaces & symbols.{extension}");
        var command = UpdateInstaller.NativeInstaller(platform, path);
        Assert.Equal(tool, Path.GetFileName(command.FileName));
        Assert.False(command.UseShellExecute);
        Assert.Contains(path, command.ArgumentList);
        Assert.Throws<InvalidDataException>(() => UpdateInstaller.NativeInstaller(platform, path + ".exe"));
    }

    [Fact]
    public void LinuxReplacementRollsBackOnLaunchFailureAndKeepsBackupAfterSuccess()
    {
        using var f = new UpdateFixture();
        var exe = f.LinuxApp();
        bool launch = false;
        var installer = new UpdateInstaller(cmd =>
        {
            Assert.Equal(exe, cmd.FileName);
            Assert.Contains("--after-update", cmd.ArgumentList);
            return launch;
        });
        UpdateState Run() => installer.ReplaceLinux(new MemoryStream(UpdateFixture.Archive()), exe, default);
        Assert.Equal(UpdateState.InstallFailed, Run());
        Assert.Equal("previous", File.ReadAllText(exe));
        launch = true;
        Assert.Equal(UpdateState.Installing, Run());
        Assert.Equal(new byte[] {4, 5, 6}, File.ReadAllBytes(exe));
        var previous = Assert.Single(f.Dir.GetDirectories("BuildFinch.previous-*"));
        Assert.Equal("previous", File.ReadAllText(Path.Combine(previous.FullName, "BuildFinch")));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe)!, "mine"), "user data");
        Assert.Equal(UpdateState.InstallFailed, Run());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("BuildFinch")]
    [InlineData("unknown")]
    public void LinuxArchiveRejectsUnsafeExtraOrDuplicateEntries(string entry)
    {
        using var f = new UpdateFixture();
        using var file = new MemoryStream(UpdateFixture.Archive(entry));
        Assert.Throws<InvalidDataException>(() =>
            UpdateInstaller.ExtractLinux(file, f.Dir.FullName, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AutomaticUpdateOptionsPreserveOptOutAndOlderBackupsDefaultToDailyDownloads()
    {
        using var f = new UpdateFixture();
        string file = Path.Combine(f.Dir.FullName, "backup.json");
        var backup = SettingsBackup.Capture(new(WeeklyUpdates: true, DownloadUpdates: false), new(), 2);
        backup.Export(file);
        var saved = SettingsBackup.Read(file);
        Assert.True(saved.WeeklyUpdates);
        Assert.False(saved.DownloadUpdates);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        json.Remove("WeeklyUpdates");
        json.Remove("DownloadUpdates");
        File.WriteAllText(file, json.ToJsonString());
        var old = SettingsBackup.Read(file);
        Assert.False(old.WeeklyUpdates);
        Assert.True(old.DownloadUpdates);
    }

    [Fact]
    public void CadenceDeferralAndRecoveryPersistAcrossRestarts()
    {
        using var f = new UpdateFixture();
        var now = DateTimeOffset.UtcNow;
        var file = new LocalFile<UpdateHistory>(f.Dir.FullName, "state.json");
        Assert.True(file.Save(new("3.5.0", "3.4.1", now.AddDays(1), "3.4.1")));
        var saved = file.Read()!;
        Assert.Equal(UpdateState.Deferred, saved.Decision("3.4.1", now));
        Assert.Equal(UpdateState.Available, saved.Decision("3.4.1", now.AddDays(1)));
        Assert.Equal(UpdateState.Skipped, saved.Decision("3.5.0", now));
        Assert.Equal(UpdateState.Available, saved.Decision("3.5.1", now));
        Assert.Equal(UpdateState.InstallFailed, saved.Recovery(new(3, 4, 0)));
        Assert.Equal(UpdateState.Installed, saved.Recovery(new(3, 4, 1)));
        Assert.Equal(UpdateState.Interrupted, new UpdateHistory(Incomplete: "3.4.1").Recovery(new(3, 4, 0)));
        Assert.Equal(TimeSpan.Zero, UpdateHistory.Interval(new(AutoUpdates: false)));
        Assert.Equal(TimeSpan.FromDays(1), UpdateHistory.Interval(new()));
        Assert.Equal(TimeSpan.FromDays(7), UpdateHistory.Interval(new(WeeklyUpdates: true)));
    }
}
