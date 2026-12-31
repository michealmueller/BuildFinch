using Avalonia.Controls;
using Avalonia.Threading;

namespace BuildFinch;

interface ITrayHost : IDisposable
{
    bool NativeWindows { get; }
    event Action? Restarted;
    bool Register(NativeMenu menu, Action restore, string tooltip);
    bool Check(string tooltip);
    void MenuChanged() { }
}

sealed class AvaloniaTrayHost(WindowIcon icon) : ITrayHost
{
    TrayIcon? tray;
    public bool NativeWindows => false;
    public event Action? Restarted { add { } remove { } }

    public bool Register(NativeMenu menu, Action restore, string tooltip)
    {
        Dispose();
        tray = new TrayIcon { Icon = icon, Menu = menu, ToolTipText = tooltip };
        tray.Clicked += (_, _) => restore();
        tray.IsVisible = true;
        return tray.IsVisible;
    }

    public bool Check(string tooltip)
    {
        if (tray?.IsVisible != true) return false;
        if (tray.ToolTipText != tooltip) tray.ToolTipText = tooltip;
        return true;
    }

    public void Dispose()
    {
        tray?.Dispose();
        tray = null;
    }
}

// Owned by the main window. One timer per process, independent of Expo refresh.
sealed class TrayRegistration(ITrayHost host, NativeMenu menu, Action restore) : IDisposable
{
    internal readonly DispatcherTimer Timer = new();
    public bool NativeWindows => host.NativeWindows;
    public void MenuChanged() => host.MenuChanged();
    public bool Available { get; private set; }
    public int Recoveries { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    public event Action? Changed;
    string tooltip = "BuildFinch";
    bool started, disposed, checking;
    bool initialRegistration = true;

    public void Start()
    {
        if (started || disposed) return;
        started = true;
        host.Restarted += Restart;
        Timer.Tick += Tick;
        Probe();
        Timer.Start();
    }

    void Tick(object? sender, EventArgs args) => Probe();
    void Restart() => Probe(restart: true);

    public void SetTooltip(string text)
    {
        if (text == tooltip) return;
        tooltip = text;
        if (Available) Probe();
    }

    public void Probe(bool restart = false)
    {
        if (checking || !started || disposed) return;
        checking = true;
        bool repair = restart || !Available;
        try
        {
            if (!repair) repair = !host.Check(tooltip);
            if (repair) Available = host.Register(menu, restore, tooltip);
            if (Available && repair && !initialRegistration) Recoveries++;
        }
        catch (Exception) { Available = false; }
        finally { checking = false; }
        if (host is not FlatpakTrayHost { Connecting: true }) initialRegistration = false;
        LastCheck = DateTimeOffset.UtcNow;
        Timer.Interval = TimeSpan.FromSeconds(Available ? 60 : 10);
        Changed?.Invoke();
    }

    public string Status => LastCheck == null ? "Starting" : !Available ? "Unavailable · retrying" :
        NativeWindows ? "Registered with Windows" : host is FlatpakTrayHost ? "Registered with desktop" : "Requested via Avalonia";

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Timer.Stop();
        Timer.Tick -= Tick;
        host.Restarted -= Restart;
        Available = false;
        host.Dispose();
    }
}
