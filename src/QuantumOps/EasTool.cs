using System.Diagnostics;
using System.Text.Json;

namespace QuantumOps;

record EasTool(string Node, string Script)
{
    public static EasTool? Find()
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(p => Path.IsPathFullyQualified(p) && Directory.Exists(p)).ToArray();
        var node = paths.Select(dir => Path.Combine(dir, OperatingSystem.IsWindows() ? "node.exe" : "node"))
            .FirstOrDefault(File.Exists);
        if (node == null) return null;
        foreach (var folder in paths)
        {
            string[] roots = [Path.Combine(folder, "node_modules"),
                Path.GetFullPath(Path.Combine(folder, "..", "lib", "node_modules"))];
            foreach (var root in roots)
            {
                var script = Path.Combine(root, "eas-cli", "bin", "run");
                if (File.Exists(script)) return new(node, script);
            }
        }
        return null;
    }

    public static string[] Profiles(string folder, string project)
    {
        if (!Guid.TryParseExact(project, "D", out _) || Directory.EnumerateFiles(folder, "app.config.*").Any())
            throw new InvalidDataException();
        JsonDocument Config(string file)
        {
            var info = new FileInfo(Path.Combine(folder, file));
            if (info.Length > 1024 * 1024 || info.LinkTarget != null) throw new InvalidDataException();
            return JsonDocument.Parse(File.ReadAllBytes(info.FullName),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        using var app = Config("app.json");
        var id = app.RootElement.GetProperty("expo").GetProperty("extra").GetProperty("eas").GetProperty("projectId");
        if (id.GetString() != project) throw new InvalidDataException();
        using var settings = Config("eas.json");
        return settings.RootElement.GetProperty("build").EnumerateObject().Select(p => p.Name)
            .Where(SafeName).ToArray();
    }

    static bool SafeName(string name) => name.Length is > 0 and <= 80 && char.IsAsciiLetterOrDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    internal ProcessStartInfo Command(string folder, string platform, string profile)
    {
        if (!SafeName(profile) || platform is not ("android" or "ios")) throw new ArgumentException();
        var start = new ProcessStartInfo(Node)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        foreach (var arg in new[] { Script, "build", "--platform", platform, "--profile", profile,
            "--non-interactive", "--no-wait", "--freeze-credentials" }) start.ArgumentList.Add(arg);
        foreach (var name in new[] { "EXPO_TOKEN", "EXPO_SESSION", "NODE_OPTIONS", "NODE_PATH", "GH_TOKEN", "GITHUB_TOKEN" })
            start.Environment.Remove(name);
        return start;
    }

    public async Task Submit(string folder, string project, string platform, string profile, CancellationToken ct)
    {
        if (!Profiles(folder, project).Contains(profile)) throw new InvalidDataException();
        ct.ThrowIfCancellationRequested();
        using var child = Process.Start(Command(folder, platform, profile)) ?? throw new IOException();
        child.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            await Task.WhenAll(child.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                child.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token), child.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            throw;
        }
        if (child.ExitCode != 0) throw new IOException();
    }
}
