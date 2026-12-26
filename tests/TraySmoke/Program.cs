using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using QuantumOps;

// Run in an interactive Windows session. Only the smoke process's own icon and HWND are used.
static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    static extern bool Notify(uint operation, ref WindowsTrayHost.IconData icon);

    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] static extern nint GetSubMenu(nint menu, int index);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(nint menu, int index);
    [DllImport("user32.dll")] static extern uint GetMenuState(nint menu, uint index, uint flags);

    static void Require(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException(scenario);
        Console.WriteLine($"Passed {scenario}");
    }

    [STAThread]
    static void Main()
    {
        if (!OperatingSystem.IsWindows()) { Console.WriteLine("Skipped Windows-only tray smoke test"); return; }
        AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();
        var window = new Window { ShowActivated = false, ShowInTaskbar = false, Width = 1, Height = 1, Opacity = 0 };
        var handle = window.TryGetPlatformHandle();
        Require(handle?.HandleDescriptor == "HWND", "native Windows host selection");
        var hwnd = handle!.Handle;
        var host = new WindowsTrayHost(window);
        var menu = new NativeMenu();
        menu.Add(new NativeMenuItem("Status") { IsEnabled = false });
        menu.Add(new NativeMenuItemSeparator());
        var child = new NativeMenu();
        var copy = new NativeMenuItem("Copy link");
        child.Add(copy);
        menu.Add(new NativeMenuItem("Latest Android") { Menu = child });
        menu.Add(new NativeMenuItem("Hidden") { IsVisible = false });
        var popup = CreatePopupMenu();
        try
        {
            List<NativeMenuItem> commands = [];
            Require(popup != 0 && WindowsTrayHost.Populate(popup, menu, commands) &&
                GetMenuItemCount(popup) == 3 && (GetMenuState(popup, 0, 0x400) & 3) != 0,
                "build native menu with disabled status, separator and hidden item omitted");
            var submenu = GetSubMenu(popup, 2);
            Require(submenu != 0 && GetMenuItemCount(submenu) == 1 && GetMenuItemID(submenu, 0) == 2 &&
                commands.Count == 2 && commands[1] == copy, "map native submenu command to the original action");
        }
        finally { if (popup != 0) DestroyMenu(popup); }
        bool restored = false;
        using var tray = new TrayRegistration(host, menu, () => restored = true);
        try
        {
            window.Show();
            tray.Start();
            Require(tray.Available && host.Check("QuantumOps tray smoke check"), "register and modify a real icon");
            window.Hide();
            var icon = new WindowsTrayHost.IconData
            {
                Size = (uint)Marshal.SizeOf<WindowsTrayHost.IconData>(),
                Window = hwnd, Flags = 0x20, Id = 1,
                Identity = WindowsTrayHost.IdentityFor(Environment.ProcessPath!), Tip = "", Info = "", InfoTitle = ""
            };
            Require(Notify(2, ref icon) && !host.Check("Probe"), "detect loss of this test icon while hidden");
            var created = RegisterWindowMessage("TaskbarCreated");
            Require(created != 0, "resolve Explorer restart message");
            SendMessage(hwnd, created, 0, 0);
            Dispatcher.UIThread.RunJobs();
            Require(tray.Recoveries == 1 && host.Check("Restored"), "restore after simulated Explorer restart");
            Require(Notify(2, ref icon), "remove only the test icon");
            tray.Probe();
            Require(tray.Recoveries == 2 && tray.Available, "restore missing registration on health check");
            SendMessage(hwnd, WindowsTrayHost.Callback, 0, 0x10401);
            Dispatcher.UIThread.RunJobs();
            Require(restored, "keyboard activation callback");
            window.Closed += (_, _) => tray.Dispose();
            window.Close();
            Require(!Notify(1, ref icon) && !tray.Timer.IsEnabled, "remove icon and stop timer on quit");
        }
        finally { tray.Dispose(); if (window.TryGetPlatformHandle() != null) window.Close(); }
    }
}
