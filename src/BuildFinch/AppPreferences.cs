using System.Diagnostics;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Styling;

namespace BuildFinch;

// All custom controls share these live brushes, including cached pages and dialogs.
// Keep fixed branding and QR colors independent from the surface and text roles.
static class Palette
{
    public const string Surface = "Surface", Header = "Header", Primary = "Primary";
    public const string Mint = "#64E1CF", OnPrimary = "OnPrimary";
    static readonly Dictionary<string, (string Light, string Dark)> Colors = new()
    {
        [Surface] = ("#FFFFFF", "#101B1C"), [Header] = ("#15233B", "#070F10"),
        [Primary] = ("#175BD4", Mint), [OnPrimary] = ("#FFFFFF", "#041210"),
        ["#124CB3"] = ("#124CB3", "#91F3E1"),
        ["#194650"] = ("#194650", "#153E36"), ["#253B56"] = ("#253B56", "#142D29"),
        ["#2A3D56"] = ("#2A3D56", "#243733"), ["#354860"] = ("#354860", "#324843"),
        ["#A1B5CE"] = ("#A1B5CE", "#A1BAB6"),
        ["#B0C5DA"] = ("#B0C5DA", "#AEC5C0"), ["#D4E1F1"] = ("#D4E1F1", "#DBEAE7"),
        ["#15233B"] = ("#15233B", "#F3FBFA"), ["#576B83"] = ("#576B83", "#AEC1BF"),
        ["#DEE5EE"] = ("#DEE5EE", "#304442"), ["#175BD4"] = ("#175BD4", Mint),
        ["#D3DDE9"] = ("#D3DDE9", "#47625E"), ["#EFF4FC"] = ("#EFF4FC", "#1D3532"),
        ["#F4F7FB"] = ("#F4F7FB", "#050C0D"), ["#F8FAFD"] = ("#F8FAFD", "#142223"),
        ["#087253"] = ("#087253", "#68DFB5"), ["#E1F7EE"] = ("#E1F7EE", "#113F38"),
        ["#AC3041"] = ("#AC3041", "#FF9DAE"), ["#FFECEF"] = ("#FFECEF", "#512636"),
        ["#98362D"] = ("#98362D", "#FFBAA0"), ["#FFECE6"] = ("#FFECE6", "#492E26"),
        ["#EFF2F6"] = ("#EFF2F6", "#233532"), ["#E6F0FF"] = ("#E6F0FF", "#113C34"),
        ["#6B50AE"] = ("#6B50AE", "#CCB7FF"), ["#D48900"] = ("#D48900", "#F8BE4A")
    };
    static readonly Dictionary<string, SolidColorBrush> Brushes = Colors.ToDictionary(
        p => p.Key, p => new SolidColorBrush(Color.Parse(p.Value.Light)));

    public static IBrush Get(string key) => Brushes.TryGetValue(key, out var brush) ? brush : Brush.Parse(key);
    public static void Apply(ThemeVariant theme)
    {
        foreach (var (key, pair) in Colors)
            Brushes[key].Color = Color.Parse(theme == ThemeVariant.Dark ? pair.Dark : pair.Light);
    }
}

record AppOptions(string Theme = "System", string StartPage = "Dashboard", bool CloseToTray = false,
    bool StartHidden = false, bool CacheBuilds = false, bool SidebarCollapsed = false, bool AutoUpdates = true,
    bool MinimizeToTaskbar = false, bool TrayTipDismissed = false, bool BackgroundConfirmed = false,
    bool WeeklyUpdates = false, bool DownloadUpdates = true, string[]? PinnedTools = null,
    string? DismissedRelease = null, bool Workbench = false, bool Frameless = true,
    int InterfaceScale = 90, bool CompactDensity = true, bool ShowHome = false);

sealed class AppPreferences
{
    internal static bool PortableLinux => OperatingSystem.IsLinux() &&
        AppContext.TryGetSwitch("BuildFinch.PortableLinux", out var portable) && portable;
    internal static bool ExternalUpdates => StoreBuild || PortableLinux;
    internal static bool StoreBuild => AppContext.TryGetSwitch("BuildFinch.Store", out var store) && store;
    public static readonly string Version = typeof(AppPreferences).Assembly.GetName().Version!.ToString(3);
    internal static readonly int[] Scales = [75, 80, 85, 90, 95, 100, 110, 125];
    public static readonly string[] Themes = ["System", "Light", "Dark"];
    public static readonly string[] Pages = ["Home", "Builds", "Dashboard", "Downloads", "Notifications", "Settings", "Analytics", "Costs", "Favorites", "About"];
    readonly string file;
    internal string Folder => Path.GetDirectoryName(Path.GetFullPath(file))!;
    public AppOptions Value { get; private set; } = new();
    public string? Warning { get; private set; }

    static bool Valid(AppOptions? options) => options != null && Themes.Contains(options.Theme) &&
        Pages.Contains(options.StartPage) && Scales.Contains(options.InterfaceScale);

    public AppPreferences(string? filename = null)
    {
        file = filename ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BuildFinch", "settings.json");
        if (PrivateSession.Enabled || !File.Exists(file)) return;
        try
        {
            var settings = JsonSerializer.Deserialize<AppOptions>(File.ReadAllText(file));
            if (!Valid(settings)) throw new JsonException();
            Value = settings!;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning = "Settings unreadable. Using defaults until you change a setting.";
        }
    }

    public void Save(AppOptions options)
    {
        if (!Valid(options)) throw new ArgumentException("Invalid settings.");
        Value = options;
        if (PrivateSession.Enabled) return;
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(Value));
                File.Move(temp, file, true);
                Warning = null;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = "Cannot save settings. Changes apply only to this session.";
        }
    }
}

record ConnectionCheck(string Result, long Milliseconds, DateTimeOffset Time)
{
    internal ProjectAccess? Access { get; init; }
}

partial class BuildsClient
{
    public async Task<ConnectionCheck> Check(CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var status = "Expo unreachable";
        ProjectAccess? access = null;
        try
        {
            var target = await ProjectPath(timeout.Token);
            var page = await List(target, 0, timeout.Token);
            access = new(ProjectState.Online, page.Access);
            status = page.Source == "expo" ? "Expo connected" : "Sample data";
        }
        catch (Exception e) when (ExpoFailure.Denied(e))
        {
            status = "Expo access denied";
            access = new(ProjectState.Denied);
        }
        catch (InvalidDataException) { status = "Expo build list unavailable"; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { status = "Connection timed out"; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
            JsonException or KeyNotFoundException or InvalidOperationException) { }
        return new(status, timer.ElapsedMilliseconds, DateTimeOffset.Now) { Access = access };
    }
}
