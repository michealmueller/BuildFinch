using Avalonia.Controls;
using Avalonia.Layout;

namespace QuantumOps;

partial class MainWindow
{
    readonly Border closePrompt = new() { IsVisible = false, Background = Color("#7515233B") };
    readonly TextBlock trayHealth = Description("");
    readonly TextBlock trayHint = Description("");
    readonly TextBlock trayActionStatus = Description("");
    bool UseTaskbar => configuration.Value.MinimizeToTaskbar || !TrayAvailable || OperatingSystem.IsLinux();
    string MinimizedLocation => OperatingSystem.IsMacOS() ? "Dock" : "Taskbar";
    string TrayLocation => OperatingSystem.IsMacOS() ? "Menu bar" : "System tray";
    string CloseBehavior => !configuration.Value.CloseToTray ? "Quit" : UseTaskbar ? MinimizedLocation : TrayLocation;
    string TrayStatus => tray?.Status ?? "Not configured";
    string TrayReport => $"Tray registration   {TrayStatus}{Environment.NewLine}" +
        $"Last tray check   {tray?.LastCheck?.ToString("u") ?? "None"}{Environment.NewLine}" +
        $"Tray recoveries   {tray?.Recoveries ?? 0}{Environment.NewLine}On close   {CloseBehavior}";

    void TrayChanged()
    {
        if (quitting || closing || lifetime.IsCancellationRequested) return;
        // If Explorer disappears while hidden, restore a route back without interrupting the user.
        if (!TrayAvailable && BackgroundReady && !IsVisible)
        {
            ShowActivated = false;
            WindowState = WindowState.Minimized;
            Show();
            ShowActivated = true;
        }
        trayActionStatus.Text = "";
        UpdateBackgroundInfo();
        if (current == Section.Settings) UpdateDiagnostics();
    }

    void UpdateBackgroundInfo()
    {
        trayHealth.Text = $"Tray status · {TrayStatus}";
        trayHint.Text = !configuration.Value.CloseToTray ? "Closing the window quits QuantumOps." :
            UseTaskbar ? $"Closing minimizes to the {MinimizedLocation.ToLowerInvariant()}. Refresh and downloads continue." :
            "Refresh and downloads continue when hidden. Open QuantumOps again to restore the window.";
    }

    async Task<bool> OpenTaskbarSettings(TextBlock feedback)
    {
        try
        {
            if (tray?.NativeWindows == true && await openUri(new Uri("ms-settings:taskbar"))) return true;
        }
        catch (Exception) { }
        feedback.Text = "Right-click the Windows taskbar, choose Taskbar settings, then enable QuantumOps under Other system tray icons.";
        return false;
    }

    Control TrayTip()
    {
        var tip = Description("To keep the Q beside the clock, turn on QuantumOps under Other system tray icons.");
        var settings = ActionButton("Taskbar settings");
        var dismiss = ActionButton("Got it");
        var banner = Box(LineUp("Auto,*,Auto,Auto", Glyph(LogoPath, Accent, 26), tip, settings, dismiss),
            "#E6F0FF", new(20, 10));
        DockPanel.SetDock(banner, Dock.Top);
        banner.IsVisible = tray?.NativeWindows == true && !configuration.Value.TrayTipDismissed;
        void Dismiss()
        {
            configuration.Save(configuration.Value with { TrayTipDismissed = true });
            banner.IsVisible = false;
        }
        settings.Click += async (_, _) => { if (await OpenTaskbarSettings(tip) && !lifetime.IsCancellationRequested) Dismiss(); };
        dismiss.Click += (_, _) => Dismiss();
        return banner;
    }

    Control BackgroundPanel(CheckBox background, ComboBox destination)
    {
        var settings = ActionButton("Open taskbar settings");
        settings.IsVisible = tray?.NativeWindows == true;
        settings.Click += async (_, _) => { await OpenTaskbarSettings(trayActionStatus); };
        var check = ActionButton("Check tray");
        check.IsEnabled = tray != null;
        check.Click += (_, _) =>
        {
            tray?.Probe();
            trayActionStatus.Text = !TrayAvailable ? "Tray unavailable. QuantumOps will retry automatically." :
                tray!.NativeWindows ? "Windows confirmed registration. Your taskbar settings control visibility." :
                "Tray icon requested. Visibility depends on your desktop.";
        };
        var quit = ActionButton("Quit QuantumOps");
        quit.Click += (_, _) => Quit();
        var destinationRow = LineUp("*,Auto", Label("Minimize to"), destination);
        destinationRow.IsVisible = !OperatingSystem.IsLinux();
        var actions = Stack(true, 8, check, settings);
        UpdateBackgroundInfo();
        trayActionStatus.IsVisible = false;
        trayActionStatus.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) trayActionStatus.IsVisible = !string.IsNullOrEmpty(trayActionStatus.Text);
        };
        return Box(Stack(false, 11, Label("Background activity", 18, Ink, true), background, destinationRow,
            trayHint, trayHealth, actions, trayActionStatus, quit), "White", new(20), 12);
    }

    void ConfirmBackground()
    {
        if (closePrompt.IsVisible) return;
        var accept = ActionButton("Keep running", primary: true);
        var cancel = ActionButton("Stay open");
        var quit = ActionButton("Quit now");
        accept.Click += (_, _) =>
        {
            configuration.Save(configuration.Value with { BackgroundConfirmed = true });
            DismissClosePrompt();
            SendToTray();
        };
        cancel.Click += (_, _) => DismissClosePrompt();
        quit.Click += (_, _) => Quit();
        var message = UseTaskbar ? $"The window will minimize to the {MinimizedLocation.ToLowerInvariant()}." :
            "The window will hide. Click the Q or launch QuantumOps again to bring it back.";
        var card = Box(Stack(false, 16, Label("Keep QuantumOps running?", 22, Ink, true),
            Description(message + " Downloads, refreshes and service checks will continue. Change this in Service Monitor or Settings → Background activity."),
            Stack(true, 10, accept, cancel, quit)), "White", new(26), 14);
        card.Width = 510;
        card.VerticalAlignment = VerticalAlignment.Center;
        closePrompt.Child = card;
        closePrompt.IsVisible = true;
        cancel.Focus();
    }

    void DismissClosePrompt()
    {
        closePrompt.IsVisible = false;
        closePrompt.Child = null;
    }
}
