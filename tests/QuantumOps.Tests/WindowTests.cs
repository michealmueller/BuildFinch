using System.Net;
using System.Net.Http.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using static QuantumOps.Tests.DesktopTests;

[assembly: AvaloniaTestApplication(typeof(QuantumOps.Tests.HeadlessApp))]

namespace QuantumOps.Tests;

public class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

public partial class WindowTests
{
    static MainWindow Open(Func<string, Page> page, Func<FilePickerSaveOptions, Task<string?>>? picker = null,
        Func<HttpResponseMessage>? file = null, Favorites? store = null, Build? saved = null, string? historyFile = null,
        AlertPreferences? settings = null, Action<ActivityItem>? popup = null, bool navigateToBuilds = true,
        Func<Uri, Task<bool>>? browser = null, bool enableTray = false)
    {
        var api = Client(req =>
        {
            var url = req.RequestUri!.PathAndQuery;
            if (url.EndsWith("/download")) return file!();
            if (url == "/projects") return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Catalog([new("test")])) };
            if (saved != null && url == "/projects/test/builds/" + saved.Id)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(saved) };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(page(url)) };
        });
        var temp = Directory.CreateTempSubdirectory();
        var window = new MainWindow(api, picker, store ?? new Favorites(temp.FullName),
            historyFile ?? Path.Combine(temp.FullName, "downloads.json"),
            settings ?? new AlertPreferences(Path.Combine(temp.FullName, "notifications.json")), popup ?? (_ => { }),
            browser: browser, enableTray: enableTray);
        window.Closed += (_, _) =>
        {
            foreach (var f in temp.GetFiles("*.json")) f.Delete();
            temp.Delete();
        };
        window.Show();
        if (navigateToBuilds) Click(Assert.Single(Buttons(window, "Builds")));
        return window;
    }

    static T[] Find<T>(Window w) => w.GetLogicalDescendants().OfType<T>().ToArray();
    static bool ActiveProjectIs(Window w, string label) =>
        Buttons(w, "Switch project").Any(b => AutomationProperties.GetHelpText(b) == label);

    static int BadgeCount(Window w, string section)
    {
        var label = Find<TextBlock>(w).Single(t => AutomationProperties.GetName(t) == section + " count");
        return int.TryParse(label.Text, out var count) ? count : 0;
    }
    static bool Has(Window w, string text) => Find<TextBlock>(w).Any(t => t.Text?.Contains(text) == true);
    static Button[] Buttons(Window w, string name) => Find<Button>(w)
        .Where(b => AutomationProperties.GetName(b) == name).ToArray();
    static void Click(Button button)
    {
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static async Task Until(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }

    [AvaloniaFact]
    public async Task FiltersAndClipboardTargetTheSelectedBuild()
    {
        var first = Item("first");
        var second = Item("second") with { Platform = "IOS", BuildProfile = "preview", Status = "ERRORED", FileType = null };
        var w = Open(_ => new("expo", "sample-mobile", [first, second]));
        try
        {
            await Until(() => Has(w, "2 of 2 loaded"));
            Assert.True(Has(w, "sample-mobile"));
            Assert.True(Buttons(w, "Download")[0].IsEnabled);
            Assert.False(Buttons(w, "Download")[1].IsEnabled);
            var filters = Find<ComboBox>(w);
            filters.Single(b => b.Items.Contains("iOS")).SelectedItem = "iOS";
            Assert.True(Has(w, "1 of 2 loaded"));
            Click(Assert.Single(Buttons(w, "Copy link")));
            await Until(() => Has(w, "Copied Expo link for iOS"));
            Assert.Equal(second.PageUrl, await w.Clipboard!.TryGetTextAsync());
            filters.Single(b => b.Items.Contains("Finished")).SelectedItem = "Finished";
            Assert.True(Has(w, "No matches"));
            filters.Single(b => b.Items.Contains("Finished")).SelectedItem = "Failed";
            Assert.True(Has(w, "1 of 2 loaded"));
            var search = Assert.Single(Find<TextBox>(w));
            search.Text = "production";
            await Until(() => Has(w, "No matches"));
            search.Text = "  PREVIEW ";
            await Until(() => Has(w, "1 of 2 loaded"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task PagingDeduplicatesAndRefreshResets()
    {
        List<string> requests = [];
        var w = Open(url =>
        {
            requests.Add(url);
            return new("expo", "mobile", url.Contains("offset=20")
                ? [Item("19"), Item("20")] : Enumerable.Range(0, 20).Select(i => Item(i.ToString())).ToArray());
        });
        try
        {
            await Until(() => Has(w, "20 of 20 loaded"));
            var more = Assert.Single(Buttons(w, "Load older builds"));
            Assert.True(more.IsVisible);
            Click(more);
            await Until(() => Has(w, "21 of 21 loaded"));
            Assert.False(more.IsVisible);
            Click(Assert.Single(Buttons(w, "Refresh")));
            await Until(() => Has(w, "20 of 20 loaded"));
            Assert.Equal(new[] { 0, 20, 0 }.Select(n => $"/projects/test/builds?offset={n}&limit=20"), requests);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task OfflineRefreshKeepsPreviousRowsAndAllowsRetry()
    {
        var online = false;
        var w = Open(_ => online ? new("sample", "Sample", [Item() with { PageUrl = null, FileType = null }])
            : throw new HttpRequestException());
        try
        {
            await Until(() => Has(w, "Disconnected"));
            online = true;
            Click(Assert.Single(Buttons(w, "Refresh")));
            await Until(() => Has(w, "1 of 1 loaded"));
            Assert.False(Assert.Single(Buttons(w, "Copy link")).IsEnabled);
            online = false;
            Click(Assert.Single(Buttons(w, "Refresh")));
            await Until(() => Has(w, "Could not load builds"));
            Assert.True(Has(w, "1 of 1 loaded"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task CancelingSavePickerNeverStartsDownload()
    {
        FilePickerSaveOptions? options = null;
        var called = false;
        var w = Open(_ => new("expo", "mobile", [Item()]), o =>
        {
            options = o;
            return Task.FromResult<string?>(null);
        }, () => { called = true; return new(HttpStatusCode.OK); });
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Download")));
            Assert.Equal(Item().FileName, options?.SuggestedFileName);
            Assert.True(options?.ShowOverwritePrompt);
            Assert.False(called);
            Assert.True(Assert.Single(Buttons(w, "Refresh")).IsEnabled);
        }
        finally { w.Close(); }
    }
    [AvaloniaTheory]
    [InlineData("save")]
    [InlineData("cancel")]
    [InlineData("failed")]
    public async Task DownloadButtonTransfersSelectedFileAndRestoresControls(string mode)
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "mobile.apk");
        byte[] bytes = [80, 75, 3, 4];
        var w = Open(_ => new("expo", "mobile", [Item()]), _ => Task.FromResult<string?>(path),
            () => mode switch
            {
                "failed" => new(HttpStatusCode.Gone),
                "cancel" => new(HttpStatusCode.OK) { Content = new StreamContent(new PausedStream(bytes)) },
                _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
            });
        try
        {
            await Until(() => Has(w, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(w, "Download")));
            var cancel = Assert.Single(Buttons(w, "Cancel"));
            if (mode == "cancel")
            {
                await Until(() => Has(w, "50%"));
                Assert.True(cancel.IsVisible);
                Assert.False(Assert.Single(Buttons(w, "Download")).IsEnabled);
                Assert.True(Assert.Single(Buttons(w, "Refresh")).IsEnabled);
                Click(cancel);
            }
            var message = mode switch
            {
                "save" => "Saved mobile.apk", "failed" => "Download failed", _ => "Download canceled"
            };
            await Until(() => Has(w, message));
            Assert.False(cancel.IsVisible);
            Assert.True(Assert.Single(Buttons(w, "Download")).IsEnabled);
            Assert.True(Assert.Single(Buttons(w, "Refresh")).IsEnabled);
            if (mode == "save") Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            else Assert.Empty(Directory.GetFiles(dir.FullName));
        }
        finally
        {
            w.Close();
            File.Delete(path);
            dir.Delete();
        }
    }

    // Keep the second chunk pending until the UI sends the cancellation token.
    sealed class PausedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            // Leave a margin above the 250 ms progress throttle even on coarse system clocks.
            await Task.Delay(Position == 0 ? 400 : Timeout.Infinite, ct);
            return await base.ReadAsync(buffer[..2], ct);
        }
    }
}
