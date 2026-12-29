namespace QuantumOps;

record BuildDiagnosis(string Area, string Advice)
{
    static readonly (string[] Signs, string Area, string Advice)[] Cases =
    [
        (["out of memory", "out_of_memory", "heap space", "oom_killed", "enomem"], "Memory limit",
            "Check the failing task for excessive parallelism or large bundles. Review the build resource class before increasing it."),
        (["no space left", "enospc"], "Disk space",
            "Check generated files, large dependencies and the archive contents. Exclude unnecessary output from the upload."),
        (["provisioning", "code_sign", "codesign", "keystore", "signing certificate", "credentials"],
            "Signing credentials", "Check certificate expiry, team, application identifier and profile entitlements in EAS Credentials. Confirm the intended build profile."),
        (["eresolve", "lockfile", "npm ci", "yarn install", "install_dependencies", "dependency resolution"],
            "Dependency installation", "Reproduce the install with the same package manager and Node version. Check that the committed lockfile matches package.json."),
        (["cocoapods", "pod install", "pod_install", "podfile"],
            "iOS dependencies", "Review the first failing pod and its deployment target. Check Podfile.lock and native package compatibility."),
        (["timed out", "timeout", "time_limit"], "Time limit",
            "Identify the last completed step. Check slow scripts and remote services before retrying."),
        (["metro", "unable to resolve module", "bundle_javascript", "bundle_react_native"],
            "JavaScript bundle", "Check import paths and filename casing. Reproduce the production bundle with Expo export for this platform."),
        (["gradle", "android_build", "kotlin"], "Android compilation",
            "Find the first failed Gradle task. Compare the JDK, Android SDK and native dependencies with the last successful build."),
        (["xcode", "fastlane", "ios_build", "compile_swift"], "iOS compilation",
            "Inspect the first compiler error before the final archive failure. Compare the Xcode image and native dependencies."),
        (["network", "econnreset", "enotfound"], "Network connection",
            "Check the failing registry or service for outages. Verify its URL and retry only once the service is reachable.")
    ];

    public static BuildDiagnosis Explain(Build build, IEnumerable<LogLine>? logs = null)
    {
        foreach (var entry in Cases)
            if (entry.Signs.Any(s => build.ErrorCode?.Contains(s, StringComparison.OrdinalIgnoreCase) == true))
                return new(entry.Area, entry.Advice);
        foreach (var line in logs ?? [])
        {
            if (!line.Error) continue;
            foreach (var entry in Cases)
                if (entry.Signs.Any(s => line.Text.Contains(s, StringComparison.OrdinalIgnoreCase)))
                    return new(entry.Area, entry.Advice);
        }
        return new("Cause unconfirmed", "Read the first failing log step. Compare the profile, recent changes and dependencies against a successful build.");
    }

    public static int Occurrences(Build build, IEnumerable<Build> loaded) =>
        string.IsNullOrWhiteSpace(build.ErrorCode) ? 0 : loaded.Append(build)
            .Where(b => b.Status == "ERRORED" && b.Platform == build.Platform && b.BuildProfile == build.BuildProfile &&
                b.ErrorCode == build.ErrorCode).DistinctBy(b => b.Id).Count();
}

partial class MainWindow
{
    string DiagnosticHint(Build build, LogLine[]? logs = null)
    {
        var hint = BuildDiagnosis.Explain(build, logs);
        var count = BuildDiagnosis.Occurrences(build, builds);
        var repeat = count > 1 ? $" · Same code on {count} failures in this platform and profile" : "";
        return $"Suggested check · {hint.Area}{repeat}\n{hint.Advice}";
    }
}
