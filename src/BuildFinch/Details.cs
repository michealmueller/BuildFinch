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
        var info = BuildFields(b);
        var side = new StackPanel { Spacing = 12 };
        var png = QrPng(b);
        if (png != null)
        {
            using var stream = new MemoryStream(png);
            qrImage = new Bitmap(stream);
            var image = new Image { Source = qrImage, Width = 244, Height = 244 };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
            side.Children.Add(Label("Scan to open in Expo", 16, Ink, true));
            side.Children.Add(image);
            side.Children.Add(ExpoButton(b));
            var share = ActionButton("Copy summary", primary: true);
            var result = Label("", 12, Muted);
            result.IsVisible = false;
            share.Click += async (_, _) =>
            {
                result.Text = await CopyText(b.ShareSummary()) ? "Summary copied." : "Cannot access clipboard.";
                result.IsVisible = true;
            };
            side.Children.Add(Stack(false, 4, share, result));
            side.Children.Add(new TextBlock { Text = b.InstallHint + " Expo may require sign-in.",
                Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap });
        }
        else side.Children.Add(Label("No Expo link available", 13, Muted));
        if (api is ExpoClient expo)
        {
            var logs = ActionButton("Build logs");
            logs.IsEnabled = !offline && !ProjectDenied;
            logs.Click += async (_, _) => { HideDetails(); await ShowBuildLog(expo, b, from); };
            side.Children.Add(logs);
            BuildAction(side, expo, b, from);
        }
        var body = LineUp("*,244", info, side);
        body.Margin = new(0, 20, 0, 0);
        var title = Label($"{b.PlatformName}   ·   {b.AppVersion ?? "—"}  ({b.AppBuildVersion ?? "—"})", 22, Ink, true);
        var content = new DockPanel();
        var against = ActionButton("Compare with…");
        against.IsEnabled = builds.Concat(older).Any(other => other.Id != b.Id);
        against.Click += (_, _) =>
        {
            HideDetails();
            ShowComparison(from, b);
        };
        var top = LineUp("*,Auto,Auto", title, against, dismiss);
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);
        content.Children.Add(new ScrollViewer { Content = body });
        ShowOverlay(content, dismiss, from, 840);
    }

    StackPanel BuildFields(Build b)
    {
        var info = new StackPanel { Spacing = 12 };
        void Field(string name, string? value)
        {
            var text = new SelectableTextBlock
            {
                Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Ink), FontSize = 14
            };
            info.Children.Add(LineUp("124,*", Label(name, 13, Muted), text));
        }
        string? Local(DateTimeOffset? time) => time?.ToLocalTime().ToString("MMM d, yyyy  HH:mm:ss zzz");
        Field("Build ID", b.Id);
        Field("Environment", b.EnvironmentName);
        Field("Profile", b.BuildProfile);
        Field("Channel", b.Channel);
        Field("Distribution", b.Distribution);
        Field("Status", b.StatusName);
        if (b.Status == "ERRORED")
        {
            Field("Error code", b.ErrorCode ?? "Unspecified");
            info.Children.Add(Box(Description(DiagnosticHint(b)), "#FFECE6", new(12), 8));
        }
        if (b.QueueDurationMs >= 0) Field("Queue time", BuildStatistics.Duration(b.QueueDurationMs));
        if (b.BuildDurationMs > 0) Field("Build time", BuildStatistics.Duration(b.BuildDurationMs));
        Field("Archive", b.IsExpired ? "Expired" : b.FileType?.ToUpperInvariant() ?? "Unavailable");
        Field("Created", Local(b.CreatedAt));
        Field("Completed", Local(b.CompletedAt));
        if (b.CompletedAt is { } end && end >= b.CreatedAt)
            Field("Total elapsed", (end - b.CreatedAt).ToString("c"));
        Field("Expires", b.Remaining is { } left ? $"{Local(b.ExpirationDate)}  ·  {left}" : Local(b.ExpirationDate));
        Field("Started by", b.InitiatedBy);
        Field("Commit", b.GitCommitHash);
        Field("Message", b.GitCommitMessage);

        return info;
    }

    async Task<bool> CopyText(string? text)
    {
        if (text == null || Clipboard == null) return false;
        try { await Clipboard.SetTextAsync(text); return true; }
        catch { return false; }
    }

    void ShowOverlay(Control content, Button dismiss, Button from, double width)
    {
        trigger = from;
        var card = Box(content, "White", new(26), 14);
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
