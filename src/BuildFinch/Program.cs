using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;

namespace BuildFinch;

class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (OperatingSystem.IsLinux() && args is ["--after-update", var parent] && int.TryParse(parent, out var pid) && pid > 0)
        {
            try
            {
                using var old = System.Diagnostics.Process.GetProcessById(pid);
                old.WaitForExit(15000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        SingleInstance? instance;
        try { instance = SingleInstance.StartOrActivate(SingleInstance.Name); }
        catch (TimeoutException) { return 1; }
        if (instance == null) return 0;
        using (instance)
            return AppBuilder.Configure(() => new App { Instance = instance, Login = args.Contains(LoginStartup.Argument) })
                .UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    }
}

public class App : Application
{
    internal bool Login { get; init; }
    internal SingleInstance? Instance { get; init; }

    public override void Initialize()
    {
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Avalonia.Media.Color.Parse(Palette.Mint) };
        Styles.Add(theme);
        RequestedThemeVariant = ThemeVariant.Default;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildFinch");
            if (PrivateSession.Requested(root)) PrivateSession.Start();
            var sharing = BetterStack.FromBuild(root);
            var log = new DiagnosticLog(root, sharing: sharing);
            AppDomain.CurrentDomain.UnhandledException += (_, _) =>
            {
                log.Record(DiagnosticCode.Crash);
                sharing?.FlushOnExit();
            };
            TaskScheduler.UnobservedTaskException += (_, e) => log.Record(e.Exception.GetBaseException() switch
            {
                IOException or UnauthorizedAccessException => DiagnosticCode.StorageException,
                HttpRequestException => DiagnosticCode.NetworkException,
                _ => DiagnosticCode.BackgroundException
            });
            log.Record(DiagnosticCode.Startup);
            desktop.Exit += (_, _) =>
            {
                log.Record(DiagnosticCode.Shutdown);
                if (sharing == null) return;
                sharing.FlushOnExit();
                sharing.Dispose();
            };
            if (OperatingSystem.IsWindows() && !PrivateSession.Enabled && !AppPreferences.StoreBuild)
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    log.ReadInstallerResults();
                });
            var window = new MainWindow(log);
            if (Login) window.PrepareLogin();
            desktop.MainWindow = window;
            Instance?.Listen(window.RequestActivation);
            // macOS can reopen the app from the Dock without starting another process.
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
                activation.Activated += (_, e) =>
                {
                    if (e.Kind == ActivationKind.Reopen) window.RequestActivation();
                };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
