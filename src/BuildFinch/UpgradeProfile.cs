using System.Text.RegularExpressions;

namespace BuildFinch;

// Optional, per-user metadata for upgrades from a vendor-specific installation.
// Public packages contain neither a prior project ID nor a credential target.
sealed record UpgradeProfile(string Prefix, string Project)
{
    public const string FileName = "upgrade-profile.json";
    public static UpgradeProfile? Read(string folder)
    {
        var profile = new LocalFile<UpgradeProfile>(folder, FileName).Read();
        return profile is { Prefix.Length: > 0 and <= 100 } &&
            Regex.IsMatch(profile.Prefix, @"\A[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*\z") &&
            Guid.TryParseExact(profile.Project, "D", out var id) && id.ToString("D") == profile.Project
            ? profile : null;
    }

    public static ICredentialStore Vault()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildFinch");
        var current = new CredentialStore();
        if (Read(folder) is not { } profile) return current;
        LoginStartup.Migrate(profile.Prefix);
        return new UpgradingVault(current, new CredentialStore(profile.Prefix + ".BuildFinch.Expo"));
    }
}

sealed class UpgradingVault(ICredentialStore current, ICredentialStore previous) : ICredentialStore
{
    public string? Read()
    {
        if (current.Read() is { } saved) return saved;
        var old = previous.Read();
        if (!string.IsNullOrWhiteSpace(old)) Save(old);
        return old;
    }

    public void Save(string token)
    {
        current.Save(token);
        if (current.Read() != token) throw new IOException("Could not verify the upgraded credential.");
        previous.Forget();
    }

    public void Forget()
    {
        // A failed delete must never resurrect an older credential at next launch.
        previous.Forget();
        current.Forget();
    }
}
