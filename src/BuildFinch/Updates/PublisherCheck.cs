using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BuildFinch;

enum PublisherStatus { NotChecked, NotApplicable, Unsigned, Verified, Invalid, Unavailable }

// The expected certificate fingerprint or Apple team is part of the signed manifest.
// A missing pin permits only a positively identified unsigned file, never a broken signature.
static class PublisherCheck
{
    public static bool ValidPin(UpdateAsset asset) => asset.Publisher == null || asset.Platform switch
    {
        "win-x64" => asset.Publisher.Length == 64 && asset.Publisher.All(Uri.IsHexDigit),
        "osx-x64" or "osx-arm64" => Regex.IsMatch(asset.Publisher, @"\A[A-Z0-9]{10}\z"),
        _ => false
    };

    public static bool Allowed(PublisherStatus status, bool strict) =>
        status is PublisherStatus.Verified or PublisherStatus.NotApplicable || !strict && status == PublisherStatus.Unsigned;

    public static string Describe(PublisherStatus status) => status switch
    {
        PublisherStatus.Verified => "Trusted signature and matching publisher",
        PublisherStatus.NotApplicable => "Linux archive · manifest verification only",
        PublisherStatus.Unsigned => "Unsigned installer · no OS publisher signature",
        PublisherStatus.Invalid => "Invalid signature or unexpected publisher",
        PublisherStatus.Unavailable => "Publisher verification unavailable",
        _ => "Not checked"
    };

    internal static PublisherStatus Evaluate(UpdateAsset asset, string identity)
    {
        if (!ValidPin(asset)) return PublisherStatus.Invalid;
        if (asset.Platform == "linux-x64") return PublisherStatus.NotApplicable;
        if (identity == "unsigned" && asset.Publisher == null) return PublisherStatus.Unsigned;
        return asset.Publisher != null && string.Equals(asset.Publisher, identity,
            asset.Platform == "win-x64" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? PublisherStatus.Verified : PublisherStatus.Invalid;
    }

    internal static ProcessStartInfo PowerShell(string script)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }) start.ArgumentList.Add(arg);
        start.Environment["PSModulePath"] = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules");
        return start;
    }

    const string WindowsProbe = """
        $ErrorActionPreference='Stop'
        $s=Get-AuthenticodeSignature -LiteralPath $env:BUILDFINCH_PACKAGE
        if($s.Status -eq 'NotSigned' -and !$s.SignerCertificate){ 'unsigned' }
        elseif($s.Status -eq 'Valid' -and $s.SignerCertificate){
            $sha=[Security.Cryptography.SHA256]::Create()
            try { [BitConverter]::ToString($sha.ComputeHash($s.SignerCertificate.RawData)).Replace('-','') }
            finally { $sha.Dispose() }
        } else { 'invalid' }
        """;

    static async Task<(int Code, string Text)> Run(ProcessStartInfo start, CancellationToken ct)
    {
        start.UseShellExecute = false;
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.Environment["LC_ALL"] = "C";
        using var child = Process.Start(start) ?? throw new IOException();
        var output = child.StandardOutput.ReadToEndAsync(ct);
        var error = child.StandardError.ReadToEndAsync(ct);
        try
        {
            await child.WaitForExitAsync(ct).ConfigureAwait(false);
            await error.ConfigureAwait(false);
            return (child.ExitCode, (await output.ConfigureAwait(false)).Trim());
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill();
            throw;
        }
    }

    internal static string MacIdentity(int code, string report)
    {
        if (Regex.IsMatch(report, @"(?m)^\s*Status: no signature\s*$")) return "unsigned";
        if (code != 0) return "invalid";
        var leaf = Regex.Match(report, @"(?m)^\s*1\.\s+Developer ID Installer: [^\r\n]+\(([A-Z0-9]{10})\)\s*$");
        return leaf.Success ? leaf.Groups[1].Value : "invalid";
    }

    public static async Task<string> RunningApplication(CancellationToken ct)
    {
        var path = Environment.ProcessPath;
        if (path == null || Path.GetFileNameWithoutExtension(path) != "BuildFinch") return "Development or test host";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var start = PowerShell(WindowsProbe);
                start.Environment["BUILDFINCH_PACKAGE"] = path;
                var probe = await Run(start, timeout.Token).ConfigureAwait(false);
                if (probe.Code != 0) return "Check unavailable";
                if (probe.Text == "unsigned") return "Unsigned";
                return probe.Text.Length == 64 && probe.Text.All(Uri.IsHexDigit)
                    ? "Trusted Windows signature" : "Invalid Windows signature";
            }
            if (OperatingSystem.IsMacOS())
            {
                var bundle = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "../.."));
                if (!bundle.EndsWith(".app", StringComparison.Ordinal)) return "Outside app bundle";
                var check = await Run(new("/usr/bin/codesign") { ArgumentList = { "--verify", "--deep", "--strict", bundle } }, timeout.Token);
                if (check.Code != 0) return "App signature invalid or absent";
                var gate = await Run(new("/usr/sbin/spctl") { ArgumentList = { "--assess", "--type", "execute", bundle } }, timeout.Token);
                return gate.Code == 0 ? "Signature valid · Gatekeeper accepted" : "Signature valid · Gatekeeper did not accept";
            }
            return "Linux · no OS publisher check";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return "Check timed out"; }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException or NotSupportedException) { return "Check unavailable"; }
    }

    public static async Task<PublisherStatus> Inspect(UpdateAsset asset, string path, CancellationToken ct)
    {
        if (asset.Platform != UpdateClient.Platform || !ValidPin(asset)) return PublisherStatus.Invalid;
        if (asset.Platform == "linux-x64") return PublisherStatus.NotApplicable;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (asset.Platform == "win-x64")
            {
                var start = PowerShell(WindowsProbe);
                start.Environment["BUILDFINCH_PACKAGE"] = path;
                var probe = await Run(start, timeout.Token).ConfigureAwait(false);
                return probe.Code == 0 ? Evaluate(asset, probe.Text) : PublisherStatus.Unavailable;
            }
            var report = await Run(new("/usr/sbin/pkgutil") { ArgumentList = { "--check-signature", path } }, timeout.Token);
            var status = Evaluate(asset, MacIdentity(report.Code, report.Text));
            if (status != PublisherStatus.Verified) return status;
            var check = await Run(new("/usr/sbin/spctl") { ArgumentList = { "--assess", "--type", "install", path } }, timeout.Token);
            return check.Code == 0 ? status : PublisherStatus.Invalid;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return PublisherStatus.Unavailable; }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException or NotSupportedException) { return PublisherStatus.Unavailable; }
    }
}
