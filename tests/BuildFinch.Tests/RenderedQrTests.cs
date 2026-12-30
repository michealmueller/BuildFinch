using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using SkiaSharp;
using ZXing;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static string? ScanWindow(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var stream = new MemoryStream();
        frame.Save(stream);
        using var bitmap = SKBitmap.Decode(stream.ToArray());
        var reader = new BarcodeReaderGeneric();
        reader.Options.PossibleFormats = [BarcodeFormat.QR_CODE];
        reader.Options.TryHarder = true;
        return reader.Decode(bitmap.Pixels.Select(p => p.Red).ToArray(), bitmap.Width,
            bitmap.Height, RGBLuminanceSource.BitmapFormat.Gray8)?.Text;
    }

    [AvaloniaFact]
    public async Task EnlargedQrKeepsTheSelectedLinkAndRestoresDetails()
    {
        var build = DesktopTests.Item() with
        {
            CreatedAt = new DateTimeOffset(2026, 12, 30, 15, 12, 0, TimeSpan.Zero),
            CompletedAt = new DateTimeOffset(2026, 12, 30, 15, 21, 14, TimeSpan.Zero),
            Channel = "stable", Distribution = "Internal", BuildProfile = "production-apk",
            GitCommitHash = "fb1d27abc123", GitCommitMessage = new string('x', 1400)
        };
        var window = Open(_ => new("expo", "mobile", [build]));
        try
        {
            await Until(() => Has(window, "1 of 1 loaded"));
            Press(window, "Details + QR");
            var preview = Assert.Single(Buttons(window, "Enlarge QR code"));
            var source = Assert.Single(Find<Expander>(window), e =>
                e.Content is StackPanel panel && panel.GetLogicalDescendants().OfType<SelectableTextBlock>()
                    .Any(t => t.Text == build.Id));
            Assert.False(source.IsExpanded);
            Assert.Equal(build.PageUrl, ScanWindow(window));
            var previewWidth = preview.Bounds.Width;
            Assert.True(previewWidth > 0);
            source.IsExpanded = true;
            Click(preview);
            Assert.Equal(build.PageUrl, ScanWindow(window));
            Assert.True(Assert.Single(Buttons(window, "Shrink QR code")).Bounds.Width > previewWidth);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.True(preview.IsFocused);
            Assert.True(source.IsExpanded);
            Assert.Equal(build.PageUrl, ScanWindow(window));
            window.Width = 800;
            window.Height = 400;
            Assert.Equal(build.PageUrl, ScanWindow(window));
            Click(preview);
            Assert.Equal(build.PageUrl, ScanWindow(window));
            Press(window, "Back to details");
            Assert.True(preview.IsFocused);
            Click(preview);
            Press(window, "Shrink QR code");
            Assert.True(preview.IsFocused);
            Press(window, "Close");
            Assert.Empty(Buttons(window, "Enlarge QR code"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RenderedQrMatchesSelectedRowAndCopyLinkAcrossBuilds()
    {
        var source = new[] {
            ("ANDROID", "685", "apk", "INTERNAL", "production-apk"),
            ("ANDROID", "684", "aab", "STORE", "production"),
            ("IOS", "428", "ipa", "STORE", "production"),
            ("ANDROID", "681", "apk", "INTERNAL", "development"),
            ("IOS", "424", "ipa", "STORE", "development")
        };
        var builds = source.Select((spec, index) =>
        {
            var id = $"924d6a43-ead3-460d-bbb0-e7460f2953{index:00}";
            return DesktopTests.Item(id) with { Platform = spec.Item1, AppBuildVersion = spec.Item2,
                FileType = spec.Item3, Distribution = spec.Item4, BuildProfile = spec.Item5,
                PageUrl = $"https://expo.dev/accounts/example/projects/project-for-testing/builds/{id}",
                GitCommitMessage = new string('x', 1400) };
        }).ToArray();
        var window = Open(_ => new("expo", "mobile", builds));
        try
        {
            await Until(() => Has(window, "5 of 5 loaded"));
            foreach (int i in new[] { 0, 1, 2, 3, 4, 0 })
            {
                Click(Buttons(window, "Copy link")[i]);
                var link = await window.Clipboard!.TryGetTextAsync();
                Assert.Equal(builds[i].PageUrl, link);
                Click(Buttons(window, "Details + QR")[i]);
                Assert.Contains(Find<SelectableTextBlock>(window), c => c.Text == builds[i].Id);
                Assert.Equal(link, ScanWindow(window));
                Click(Assert.Single(Buttons(window, "Close")));
            }
        }
        finally { window.Close(); }
    }
}
