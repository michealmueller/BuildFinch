using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace BuildFinch;

partial class MainWindow
{
    internal Control FileTool(Action home, bool inspect, Func<string, Task<string?>>? pickFile = null)
    {
        localGuide = "Developer-Tools";
        var back = ActionButton(BackToHub);
        back.Click += (_, _) => home();
        string title = inspect ? "Artifact inspector" : "File verification";
        var select = ActionButton(inspect ? "Choose package" : "Choose file", primary: true);
        var compare = ActionButton("Compare package");
        compare.IsVisible = false;
        var stop = ActionButton("Cancel");
        stop.IsVisible = false;
        var status = Description("");
        var drop = Box(Stack(false, 10, Label(inspect ? "Drop an APK, AAB or IPA here" : "Drop a file here", 17, Ink, true),
            Description("Files stay on this device. Nothing is installed or uploaded."), Stack(true, 10, select, compare, stop), status),
            "#EFF4FC", new(20), 12);
        var results = new StackPanel { Spacing = 12 };
        var feedback = Description("");
        var expected = new TextBox { Watermark = "Paste a SHA-256 checksum", MaxLength = 128 };
        AutomationProperties.SetName(expected, "Expected SHA-256");
        var verify = ActionButton("Verify", primary: true);
        var reset = ActionButton("Clear checks");
        var form = Stack(false, 12, Label("Check this file", 17, Ink, true), expected);
        var checks = Box(form, "White", new(20), 12);
        checks.IsVisible = false;
        var body = Stack(false, 16, back, Label(title, 28, Ink, true), drop, results, checks);
        body.MaxWidth = 840;
        body.Margin = new(32);
        var view = new ScrollViewer { Content = body };
        CancellationTokenSource? work = null;
        FileDigest? digest = null;
        string? selectedPath = null;
        stop.Click += (_, _) => work?.Cancel();
        view.DetachedFromVisualTree += (_, _) => work?.Cancel();

        async Task<string?> Pick(string prompt, bool package = false)
        {
            try
            {
                if (pickFile != null) return await pickFile(prompt);
                using var item = (await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = prompt,
                    FileTypeFilter = package ? [new("Mobile packages") { Patterns = ["*.apk", "*.aab", "*.ipa"] }] : null
                })).FirstOrDefault();
                return item?.TryGetLocalPath();
            }
            catch (Exception) { status.Text = "Could not open the file picker."; return null; }
        }

        var paths = new Dictionary<string, string>();
        Action clearChecks = () => expected.Text = "";
        void Option(string name, string placeholder)
        {
            var choose = ActionButton(name);
            var file = Label(placeholder, 13, Muted);
            var clear = ActionButton("Remove");
            AutomationProperties.SetName(clear, "Remove " + name);
            clear.IsVisible = false;
            void Update(string? path)
            {
                if (path == null) paths.Remove(name);
                else paths[name] = path;
                file.Text = path == null ? placeholder : Path.GetFileName(path);
                clear.IsVisible = path != null;
                feedback.Text = "";
            }
            choose.Click += async (_, _) => { if (await Pick(name) is { } path) Update(path); };
            clear.Click += (_, _) => Update(null);
            clearChecks += () => Update(null);
            form.Children.Add(LineUp("165,*,Auto", choose, file, clear));
        }
        Option("Checksum list", "Optional SHA256SUMS.txt with the exact filename");
        Option("Signature", "Optional detached signature for the list or file");
        Option("Public key", "Defaults to the embedded BuildFinch key");
        form.Children.Add(Description("With a list, the signature covers the list. Otherwise it covers the file. Use a trusted ECDSA public key in PEM format and a DER signature with SHA-256."));
        form.Children.Add(Stack(true, 10, verify, reset));
        form.Children.Add(feedback);
        expected.TextChanged += (_, _) => feedback.Text = "";
        reset.Click += (_, _) => clearChecks();

        verify.Click += async (_, _) =>
        {
            if (digest is not { } file || selectedPath is not { } path || work != null) return;
            feedback.Foreground = Color("#AC3041");
            feedback.Text = "";
            using var operation = work = new();
            form.IsEnabled = select.IsEnabled = false;
            stop.IsVisible = true;
            status.Text = "Checking the file again…";
            try
            {
                var ct = operation.Token;
                await using var current = File.OpenRead(path);
                if (await FileDigest.ReadAsync(path, current, ct) != file)
                {
                    feedback.Text = "The selected file changed. Choose it again to calculate a new hash.";
                    return;
                }
                byte[]? list = paths.TryGetValue("Checksum list", out var listPath)
                    ? await FileVerification.ReadSmall(listPath, 1024 * 1024, ct) : null;
                string? fingerprint = null;
                if (paths.TryGetValue("Signature", out var sigPath))
                {
                    string? pem = paths.TryGetValue("Public key", out var keyPath)
                        ? Encoding.UTF8.GetString(await FileVerification.ReadSmall(keyPath, 16384, ct)) : null;
                    var sig = await FileVerification.ReadSmall(sigPath, 1024, ct);
                    fingerprint = FileVerification.VerifySignature(file, list, sig, pem);
                }
                else if (paths.ContainsKey("Public key")) { feedback.Text = "Choose a signature to verify with this key."; return; }
                var pasted = expected.Text?.Trim();
                if (list == null && string.IsNullOrEmpty(pasted) && fingerprint == null)
                {
                    feedback.Text = "Paste a checksum or select a checksum list or signature.";
                    return;
                }
                if ((list != null && !FileVerification.Matches(file, FileVerification.Checksum(list, file.Name))) ||
                    (!string.IsNullOrEmpty(pasted) && !FileVerification.Matches(file, pasted)))
                {
                    feedback.Text = "Checksum mismatch. Do not use this file.";
                    return;
                }
                feedback.Foreground = Color("#087253");
                feedback.Text = fingerprint == null
                    ? "Checksum matches. No signature was checked."
                    : (list == null ? "File signature verified." : "List signature verified and file checksum matches.") +
                        (paths.ContainsKey("Public key") ? "\nSelected key SHA-256: " + fingerprint : " Signed with the BuildFinch key.");
            }
            catch (OperationCanceledException) { }
            catch (InvalidDataException ex) { feedback.Text = ex.Message; }
            catch (Exception) { feedback.Text = "Verification failed. Check the files, signature and trusted public key."; }
            finally
            {
                work = null;
                stop.IsVisible = false;
                status.Text = "";
                form.IsEnabled = select.IsEnabled = true;
            }
        };

        MobilePackage? original = null;
        var comparison = new StackPanel { Spacing = 10 };
        async Task LoadFile(string path, bool comparing = false)
        {
            if (work != null) return;
            using var operation = work = new();
            var ct = operation.Token;
            comparison.Children.Clear();
            if (!comparing)
            {
                results.Children.Clear();
                compare.IsVisible = false;
                original = null;
                digest = null;
                selectedPath = null;
            }
            checks.IsVisible = select.IsEnabled = compare.IsEnabled = false;
            stop.IsVisible = true;
            if (!inspect) clearChecks();
            feedback.Text = "";
            status.Text = "Reading " + Path.GetFileName(path) + "…";
            try
            {
                var (file, package) = await Task.Run(async () =>
                {
                    using var stream = File.OpenRead(path);
                    var metadata = inspect ? MobilePackage.Inspect(stream, path, ct) : null;
                    stream.Position = 0;
                    return (await FileDigest.ReadAsync(path, stream, ct), metadata);
                }, ct);
                ct.ThrowIfCancellationRequested();
                status.Text = "";
                if (comparing && original != null && digest != null && package != null)
                {
                    comparison.Children.Add(PackageComparison(digest, original, file, package));
                    return;
                }
                digest = file;
                selectedPath = path;
                var copy = ActionButton("Copy SHA-256");
                copy.Click += async (_, _) => status.Text = await CopyText(file.Sha256) ? "Checksum copied." : "Cannot access clipboard.";
                results.Children.Add(Box(Stack(false, 10,
                    LineUp("*,Auto", FileValue(file.Name), Label(TransferProgress.Size(file.Size), 14, Muted)),
                    LineUp("*,Auto", Label("SHA-256", 13, Muted), copy), FileValue(file.Sha256)), "White", new(20), 12));
                if (package != null)
                {
                    original = package;
                    compare.IsVisible = true;
                    results.Children.Add(comparison);
                    var fields = new StackPanel { Spacing = 12 };
                    foreach (var pair in package.Fields)
                        fields.Children.Add(LineUp("160,*", Label(pair.Key, 13, Muted), FileValue(pair.Value)));
                    fields.Children.Add(Description("Declared metadata only. Resource references may be unresolved. This does not verify the package publisher."));
                    results.Children.Add(Box(fields, "White", new(20), 12));
                }
                checks.IsVisible = !inspect;
            }
            catch (OperationCanceledException) { status.Text = "Canceled."; }
            catch (Exception) { status.Text = inspect ? "Cannot inspect this package. Choose a readable APK, AAB or IPA." : "Cannot read this file."; }
            finally { work = null; select.IsEnabled = compare.IsEnabled = true; stop.IsVisible = false; }
        }

        select.Click += async (_, _) => { if (await Pick(title, inspect) is { } path) await LoadFile(path); };
        compare.Click += async (_, _) => { if (await Pick("Compare package", true) is { } path) await LoadFile(path, true); };
        DragDrop.SetAllowDrop(drop, true);
        drop.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = work == null && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        drop.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            e.Handled = true;
            if (e.DataTransfer.TryGetFiles()?.ToArray() is [IStorageFile item] && item.TryGetLocalPath() is { } path)
                await LoadFile(path);
            else status.Text = "Drop one local file at a time.";
        });
        return view;
    }

    static Control FileValue(string value) => new SelectableTextBlock
    {
        Text = value, TextWrapping = TextWrapping.Wrap, Foreground = Color(Ink), FontSize = 14
    };

    static Control PackageComparison(FileDigest first, MobilePackage original, FileDigest second, MobilePackage next)
    {
        var changes = new StackPanel { Spacing = 10 };
        void Row(string field, string before, string after) =>
            changes.Children.Add(LineUp("160,*,*", Label(field, 13, Muted), FileValue(before), FileValue(after)));
        changes.Children.Add(Label("Package comparison", 17, Ink, true));
        Row("Field", first.Name, second.Name);
        Row("Size", $"{first.Size:N0} bytes", $"{second.Size:N0} bytes");
        bool different = false;
        foreach (var field in original.Fields.Keys.Union(next.Fields.Keys))
        {
            string? before = original.Fields.GetValueOrDefault(field), after = next.Fields.GetValueOrDefault(field);
            if (before == after) continue;
            different = true;
            Row(field, before ?? "—", after ?? "—");
        }
        if (!different) changes.Children.Add(Description("No differences in declared metadata."));
        changes.Children.Add(Description(first.Sha256 == second.Sha256 ? "SHA-256 matches." : "SHA-256 differs."));
        return Box(changes, "#F8FAFD", new(20), 12);
    }
}
