using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using QRCoder;

namespace BuildFinch;

partial class MainWindow
{
    readonly Border overlay = new() { IsVisible = false, Background = Color("#7515233B") };
    Bitmap? qrImage;
    Action? restoreDetails;
    Button? trigger;

    internal static byte[]? QrPng(Build build)
    {
        if (build.ExpoPage is not { } page) return null;
        return PngByteQRCodeHelper.GetQRCode(page.AbsoluteUri, QRCodeGenerator.ECCLevel.M, 8);
    }

    void HideDetails()
    {
        logRequest?.Cancel();
        logRequest?.Dispose();
        logRequest = null;
        usageDialog?.Cancel();
        usageDialog?.Dispose();
        usageDialog = null;
        ClosePicker();
        overlay.IsVisible = false;
        overlay.Child = null;
        restoreDetails = null;
        qrImage?.Dispose();
        qrImage = null;
        trigger?.Focus();
        trigger = null;
    }

    void ShowDetails(Build b, Button from)
    {
        sessionLog.History.Record(DiagnosticCode.DetailsOpened);
        var dismiss = ActionButton("Close");
        dismiss.Click += (_, _) => HideDetails();
        var title = Label($"{b.PlatformName} {b.AppVersion ?? "—"} ({b.AppBuildVersion ?? "—"})", 21, Ink, true);
        var subtitle = Label($"{b.ProjectSlug ?? project.Text}  ·  {b.CreatedAt.LocalDateTime:MMM d, yyyy  HH:mm}", 13, Muted);
        var header = LineUp("*,Auto,Auto", Stack(false, 3, title, subtitle), BuildStatusBadge(b), dismiss);
        header.Margin = new(22, 14);
        DockPanel.SetDock(header, Dock.Top);

        var actions = Stack(true, 8);
        var against = ActionButton("Compare with…");
        against.IsEnabled = builds.Concat(older).Any(other => other.Id != b.Id);
        against.Click += (_, _) =>
        {
            HideDetails();
            ShowComparison(from, b);
        };
        if (api is ExpoClient expo)
        {
            var logs = ActionButton("Build logs");
            logs.IsEnabled = !offline && !ProjectDenied;
            logs.Click += async (_, _) => { HideDetails(); await ShowBuildLog(expo, b, from); };
            actions.Children.Add(logs);
        }
        actions.Children.Add(against);
        if (api is ExpoClient client)
            BuildAction(actions, client, b, from);

        var footer = LineUp("*,Auto", actions);
        footer.Margin = new(18, 12);
        DockPanel.SetDock(footer, Dock.Bottom);
        var info = new ScrollViewer { Content = Box(BuildFields(b, grouped: true), "White", new(22)) };
        var layout = new DockPanel { Children = { header, footer } };
        var content = new Grid { Children = { layout } };
        layout.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Height < 420;
            header.Margin = new(22, compact ? 5 : 14);
            footer.Margin = new(18, compact ? 5 : 12);
        };
        Control body;
        if (QrPng(b) is { } png)
        {
            using var stream = new MemoryStream(png);
            qrImage = new Bitmap(stream);
            var qr = QrPanel(b, qrImage, layout, content);
            body = LineUp("*,300", info, qr);

            var share = ActionButton("Copy summary");
            var result = Label("", 12, Muted);
            result.IsVisible = false;
            share.Click += async (_, _) =>
            {
                result.Text = await CopyText(b.ShareSummary()) ? "Summary copied." : "Cannot access clipboard.";
                result.IsVisible = true;
            };
            var copy = Stack(false, 3, share, result);
            Grid.SetColumn(copy, 1);
            footer.Children.Add(copy);
        }
        else body = LineUp("*,Auto", info, Box(Label("No Expo link available", 13, Muted), "#F8FAFD", new(20)));
        layout.Children.Add(new Border { Child = body, BorderBrush = Color(Line), BorderThickness = new(0, 1) });
        ShowOverlay(content, dismiss, from, 900, padding: 0);
    }

    Control QrPanel(Build b, Bitmap bitmap, DockPanel layout, Grid content)
    {
        Button QrButton(string name, int size)
        {
            var image = new Image { Source = bitmap, MaxWidth = size, MaxHeight = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
            var button = new Button
            {
                Content = image, Padding = new(0), Background = Brushes.White, BorderBrush = Color(Line),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            Avalonia.Automation.AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            return button;
        }

        var preview = QrButton("Enlarge QR code", 224);
        var enlarged = QrButton("Shrink QR code", 500);
        var back = ActionButton("Back to details");
        var top = LineUp("*,Auto", Label("Scan to open in Expo", 18, Ink, true), back);
        top.Margin = new(0, 0, 0, 10);
        DockPanel.SetDock(top, Dock.Top);
        var zoom = new DockPanel { IsVisible = false, Margin = new(18), Children = { top, enlarged } };
        content.Children.Add(zoom);
        void Restore()
        {
            restoreDetails = null;
            zoom.IsVisible = false;
            layout.IsVisible = true;
            preview.Focus();
        }
        preview.Click += (_, _) =>
        {
            restoreDetails = Restore;
            layout.IsVisible = false;
            zoom.IsVisible = true;
            back.Focus();
        };
        back.Click += (_, _) => Restore();
        enlarged.Click += (_, _) => Restore();

        var heading = Label("Scan to open in Expo", 16, Ink, true);
        var expand = Label("Click QR code to enlarge", 12, Accent);
        var launch = ExpoButton(b, primary: true);
        heading.HorizontalAlignment = expand.HorizontalAlignment = launch.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = Description(b.InstallHint + " Expo may require sign-in.");
        hint.TextAlignment = TextAlignment.Center;
        hint.FontSize = 13;
        var panel = Stack(false, 12, heading, Stack(false, 4, preview, expand), launch, hint);
        var inset = Box(panel, "#F8FAFD", new(18));
        var viewer = new ScrollViewer { Background = inset.Background, Content = inset };
        // Keep the entire code above the fold when the window is short.
        viewer.SizeChanged += (_, e) =>
        {
            var available = e.NewSize.Height - heading.Bounds.Height - panel.Spacing - inset.Padding.Top - inset.Padding.Bottom;
            preview.MaxWidth = preview.MaxHeight = Math.Clamp(available, 100, 226);
        };
        return viewer;
    }

    StackPanel BuildFields(Build b, bool grouped = false)
    {
        var info = new StackPanel { Spacing = grouped ? 16 : 12 };
        Control Field(string name, string? value)
        {
            var text = new SelectableTextBlock
            {
                Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Ink), FontSize = 14
            };
            var label = Label(name, 13, Muted);
            return grouped ? Stack(false, 3, label, text) : LineUp("124,*", label, text);
        }
        static Expander Section(string title, string? summary, params Control[] fields) => new()
        {
            Header = LineUp("Auto,*", Label(title, 14, Ink, true), Label(summary ?? "", 13, Muted)),
            Content = Stack(false, 12, fields),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        string? Local(DateTimeOffset? time) => time?.ToLocalTime().ToString("MMM d, yyyy  HH:mm:ss zzz");
        var id = Field("Build ID", b.Id);
        var environment = Field("Environment", b.EnvironmentName);
        var profile = Field("Profile", b.BuildProfile);
        var channel = Field("Channel", b.Channel);
        var distribution = Field("Distribution", b.Distribution);
        var archive = Field("Archive", b.IsExpired ? "Expired" : b.FileType?.ToUpperInvariant() ?? "Unavailable");
        var expires = Field("Expires", b.Remaining is { } left ? $"{Local(b.ExpirationDate)}  ·  {left}" : Local(b.ExpirationDate));
        var by = Field("Started by", b.InitiatedBy);
        var commit = Field("Commit", b.GitCommitHash);
        var message = Field("Message", b.GitCommitMessage);

        var durations = new List<Control>();
        if (b.QueueDurationMs >= 0) durations.Add(Field("Queue time", BuildStatistics.Duration(b.QueueDurationMs)));
        if (b.BuildDurationMs > 0) durations.Add(Field("Build time", BuildStatistics.Duration(b.BuildDurationMs)));
        var dates = new List<Control> { Field("Created", Local(b.CreatedAt)), Field("Completed", Local(b.CompletedAt)) };
        string? elapsed = null;
        if (b.CompletedAt is { } end && end >= b.CreatedAt)
        {
            var total = end - b.CreatedAt;
            elapsed = BuildStatistics.Duration(total.TotalMilliseconds);
            dates.Add(Field("Total elapsed", total.ToString("c")));
        }

        if (!grouped) info.Children.AddRange([id, environment, profile, channel, distribution, Field("Status", b.StatusName)]);
        if (b.Status == "ERRORED")
        {
            info.Children.Add(Field("Error code", b.ErrorCode ?? "Unspecified"));
            info.Children.Add(Box(Description(DiagnosticHint(b)), "#FFECE6", new(12), 8));
        }
        if (grouped)
        {
            var hash = b.GitCommitHash;
            info.Children.AddRange([
                Label("Configuration", 17, Ink, true),
                LineUp("*,*", environment, profile),
                LineUp("*,*", channel, distribution),
                LineUp("*,*", archive, expires),
                Section("Timing", elapsed, [.. durations, .. dates]),
                Section("Source & build ID", hash is { Length: > 7 } ? hash[..7] : hash, id, by, commit, message)
            ]);
        }
        else info.Children.AddRange([.. durations, archive, .. dates, expires, by, commit, message]);
        return info;
    }

    async Task<bool> CopyText(string? text)
    {
        if (text == null || Clipboard == null) return false;
        try { await Clipboard.SetTextAsync(text); return true; }
        catch { return false; }
    }

    void ShowOverlay(Control content, Button dismiss, Button from, double width, int padding = 26)
    {
        trigger = from;
        var card = Box(content, "White", new(padding), 14);
        card.MaxWidth = width;
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        card.MaxHeight = 640;
        card.Margin = new(20);
        card.VerticalAlignment = VerticalAlignment.Center;
        overlay.Child = card;
        overlay.IsVisible = true;
        dismiss.Focus();
    }
}
