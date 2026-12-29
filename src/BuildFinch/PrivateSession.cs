using System.Collections.Concurrent;
using Avalonia.Controls;

namespace BuildFinch;

sealed class MemoryVault : ICredentialStore
{
    string? token;
    public string? Read() => token;
    public void Save(string value) => token = value;
    public void Forget() => token = null;
}

// Choose once, before reading the profile. A restart prevents data crossing the mode boundary.
static class PrivateSession
{
    public static bool Enabled { get; private set; }
    static readonly ConcurrentDictionary<string, string> Values = new();
    public static void Start() => Enabled = true;
    public static bool UsesMemory(string name) => Enabled && !name.StartsWith("update-", StringComparison.Ordinal)
        && name != "session-mode.json";
    public static string? Read(string key) => Values.GetValueOrDefault(key);
    public static void Write(string key, string? value)
    {
        if (value == null) Values.TryRemove(key, out _);
        else Values[key] = value;
    }
    public static void Clear(string file)
    {
        foreach (var key in Values.Keys.Where(k => Path.GetFileName(k) == file)) Values.TryRemove(key, out _);
    }
    public static bool Requested(string folder) => File.Exists(Path.Combine(folder, "session-mode.json"));
    public static bool Set(string folder, bool enabled) =>
        new LocalFile<string>(folder, "session-mode.json").Save(enabled ? "session" : null);
}

partial class MainWindow
{
    Control PrivacyOptions()
    {
        var root = configuration.Folder;
        var message = Description(PrivateSession.Enabled ? "Session-only mode active. Quit the app to discard session data." :
            "Normal profile active. Switching modes leaves the existing profile intact.");
        var toggle = new CheckBox { Content = "Use session-only mode after restart", IsChecked = PrivateSession.Requested(root) };
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (PrivateSession.Requested(root) == (toggle.IsChecked == true)) return;
            if (!PrivateSession.Set(root, toggle.IsChecked == true))
            {
                toggle.IsChecked = PrivateSession.Requested(root);
                message.Text = "Could not change startup mode. Check local storage.";
            }
            else message.Text = "Quit BuildFinch completely and reopen to switch modes.";
        };
        var retention = Filter(155, "Count limits", "1 day", "7 days", "30 days");
        int[] days = [0, 1, 7, 30];
        retention.SelectedIndex = Array.IndexOf(days, monitor.Options.RetentionDays);
        var apply = ActionButton("Apply retention");
        var confirm = ActionButton("Confirm retention");
        confirm.IsVisible = false;
        apply.Click += (_, _) => confirm.IsVisible = !confirm.IsVisible;
        retention.SelectionChanged += (_, _) => confirm.IsVisible = false;
        confirm.Click += (_, _) =>
        {
            confirm.IsVisible = false;
            if (monitor.Checking) { message.Text = "Wait for service checks to finish and retry."; return; }
            monitor.Retain(days[retention.SelectedIndex]);
            message.Text = monitor.Warning ?? "Service retention updated. Reopen Privacy Center for new sizes.";
        };
        return FindingsGroup("Session mode and service retention", Stack(false, 8, toggle, message,
            Description("Session mode uses memory for Expo credentials, settings, projects, favorites, searches, budgets, monitors and histories. Downloads, exports, updates and this mode choice persist."),
            Description("Limit service readings, hourly totals, closed incidents and maintenance history. Shorter limits delete older entries immediately. Active outages stay. Domain watches have separate limits."),
            LineUp("*,Auto", retention, apply), confirm), false);
    }
}
