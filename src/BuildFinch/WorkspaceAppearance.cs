using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace BuildFinch;

record WindowPlacement(int X, int Y, double Width, double Height, bool Maximized);

partial class MainWindow
{
    readonly LayoutTransformControl scaledWorkspace = new() { Name = "ScaledWorkspace" };
    bool startupOpened;
    double UiScale => configuration.Value.InterfaceScale / 100d;
    Action? syncAppearance;

    void ApplyWorkspacePreferences()
    {
        if (scaledWorkspace.LayoutTransform is not ScaleTransform transform || transform.ScaleX != UiScale)
            scaledWorkspace.LayoutTransform = new ScaleTransform(UiScale, UiScale);
        dashboardBody.Spacing = configuration.Value.CompactDensity ? 12 : 22;
        if (titleBar != null)
        {
            FitSidebar(scaledWorkspace.Bounds.Height / UiScale);
            UpdateNavigation();
        }
        syncAppearance?.Invoke();
    }

    void Zoom(int step)
    {
        var levels = AppPreferences.Scales;
        int index = Array.IndexOf(levels, configuration.Value.InterfaceScale);
        int scale = step == 0 ? 90 : levels[Math.Clamp(index + step, 0, levels.Length - 1)];
        if (configuration.Value.InterfaceScale == scale) return;
        configuration.Save(configuration.Value with { InterfaceScale = scale });
        ApplyWorkspacePreferences();
        preferencesStatus.Text = configuration.Warning ?? $"Interface scale set to {scale}%.";
    }

    static KeyModifiers ZoomModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
    bool HandleZoom(KeyEventArgs e)
    {
        if (e.KeyModifiers == (ZoomModifier | KeyModifiers.Shift) && e.Key == Key.OemPlus)
        {
            Zoom(1);
            return true;
        }
        if (e.KeyModifiers != ZoomModifier) return false;
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus: Zoom(1); break;
            case Key.Subtract or Key.OemMinus: Zoom(-1); break;
            case Key.D0 or Key.NumPad0: Zoom(0); break;
            default: return false;
        }
        return true;
    }

    void ZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != ZoomModifier || e.Delta.Y == 0 || closing || quitting) return;
        Zoom(Math.Sign(e.Delta.Y));
        e.Handled = true;
    }

    void RestoreWindowPlacement()
    {
        if (PrivateSession.Enabled) return;
        var file = new LocalFile<WindowPlacement>(configuration.Folder, "window.json");
        var saved = file.Read();
        if (saved != null && saved.Width >= MinWidth && saved.Height >= MinHeight &&
            Screens.ScreenFromPoint(new PixelPoint(saved.X, saved.Y)) is { } monitor)
        {
            var area = monitor.WorkingArea;
            var scale = monitor.Scaling;
            Width = Math.Clamp(saved.Width, MinWidth, Math.Max(MinWidth, area.Width / scale));
            Height = Math.Clamp(saved.Height, MinHeight, Math.Max(MinHeight, area.Height / scale));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(
                Math.Clamp(saved.X, area.X, Math.Max(area.X, area.Right - (int)Math.Ceiling(Width * scale))),
                Math.Clamp(saved.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(Height * scale))));
            if (saved.Maximized) WindowState = WindowState.Maximized;
        }

        WindowPlacement? normal = WindowState == WindowState.Maximized ? saved : null;
        void Remember()
        {
            if (!startupOpened || !IsVisible || WindowState != WindowState.Normal ||
                Bounds.Width < MinWidth || Bounds.Height < MinHeight) return;
            normal = new(Position.X, Position.Y, Bounds.Width, Bounds.Height, false);
        }
        Opened += (_, _) =>
        {
            normal ??= new(Position.X, Position.Y, Width, Height, false);
            saved ??= normal;
        };
        PositionChanged += (_, _) => Remember();
        SizeChanged += (_, _) => Remember();
        Closing += (_, _) =>
        {
            if (normal == null) return;
            var placement = normal with { Maximized = WindowState == WindowState.Maximized };
            if (placement != saved && !PrivateSession.Enabled && file.Save(placement)) saved = placement;
        };
    }
}
