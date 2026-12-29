using Avalonia.Controls;
using Avalonia.Layout;

namespace BuildFinch;

partial class MainWindow
{
    readonly UpdateJournal journal;
    PublisherStatus publisher;
    string installedSignature = "Run diagnostics to check";
    string manifestCheck = "Not checked", packageCheck = "Not checked";
    string? rollbackStatus;
    bool rollingBack;
    const string ReadyTitle = "BuildFinch update ready";

    string SecurityReport() => string.Join(Environment.NewLine,
        $"Running app   {installedSignature}",
        $"Release manifest   {manifestCheck}",
        $"Size and SHA-256   {packageCheck}",
        $"Installer publisher   {PublisherCheck.Describe(publisher)}",
        $"Require signed installers   {(journal.Strict ? "On" : "Off")} (Windows and macOS)",
        $"Recovery target   {(updates.CanRollBack ? UpdateClient.PreviousRelease : "None")}");

    void RecordUpdate(UpdateResult result)
    {
        if (result.State == UpdateState.Checking)
        {
            publisher = PublisherStatus.NotChecked;
            manifestCheck = packageCheck = "Not checked";
        }
        if (result.Asset != null) manifestCheck = "Signature verified";
        if (result.State == UpdateState.Untrusted) manifestCheck = "Rejected";
        if (result.State == UpdateState.IntegrityFailure)
        {
            packageCheck = "Failed";
            publisher = PublisherStatus.NotChecked;
        }
        if (result.State == UpdateState.Ready)
        {
            if (journal.Record(result.Version, UpdateEvent.Ready) && preferences.Value.Desktop && !closing)
                TryPopup(new(ReadyTitle, $"Version {result.Version} is ready. Open Updates to review and restart.", DateTimeOffset.Now));
        }
        else if (result.State is UpdateState.IntegrityFailure or UpdateState.PublisherBlocked or UpdateState.Untrusted)
            journal.Record(result.Version, UpdateEvent.Rejected);
        else if (result.State == UpdateState.InstallFailed) journal.Record(result.Version, UpdateEvent.InstallFailed);
        else if (result.State == UpdateState.Interrupted) journal.Record(result.Version, UpdateEvent.Interrupted);
        else if (result.State == UpdateState.Canceled) journal.Record(result.Version, UpdateEvent.Canceled);
        if (current == Section.Notifications) DrawActivity();
    }

    Control UpdateSecurityPanel(out Action refresh)
    {
        var strict = new CheckBox { Content = "Require a trusted publisher", IsChecked = journal.Strict,
            IsVisible = UpdateClient.Platform != "linux-x64" };
        var report = Description("");
        var history = Stack(false, 10);
        var rollback = ActionButton($"Roll back to {UpdateClient.PreviousRelease}");
        var result = Description("");
        var cancel = ActionButton("Cancel rollback");
        cancel.Click += (_, _) => { if (rollingBack) transfer?.Cancel(); };
        rollback.Click += async (_, _) => await RollBack();
        strict.IsCheckedChanged += async (_, _) =>
        {
            bool value = strict.IsChecked == true;
            if (journal.Strict == value) return;
            if (!journal.SetStrict(value)) { strict.IsChecked = journal.Strict; displayUpdate?.Invoke(); return; }
            if (update.State == UpdateState.Ready && !PublisherCheck.Allowed(publisher, value))
                SetUpdate(update with { State = UpdateState.PublisherBlocked });
            else if (update.State == UpdateState.PublisherBlocked && publisher == PublisherStatus.Unsigned && !value)
                await FetchUpdate(false, cacheOnly: true);
            else { displayUpdate?.Invoke(); UpdateDiagnostics(); }
        };
        UpdateEntry? newest = null;
        refresh = () =>
        {
            report.Text = SecurityReport();
            strict.IsEnabled = !Updating;
            rollback.IsEnabled = updates.CanRollBack && !Updating && downloads.Jobs.Count == 0 && !closing;
            cancel.IsVisible = rollingBack && update.State != UpdateState.Installing;
            result.Text = rollbackStatus ?? (downloads.Jobs.Count > 0 ? "Finish build downloads before rollback." : "");
            result.IsVisible = result.Text.Length > 0;
            if (newest == journal.Entries.FirstOrDefault()) return;
            newest = journal.Entries.FirstOrDefault();
            history.Children.Clear();
            foreach (var entry in journal.Entries)
                history.Children.Add(Stack(false, 2, Label($"{entry.Version}   ·   {entry.Description}", 14, Ink, true),
                    Label(entry.Time.LocalDateTime.ToString("g"), 12, Muted)));
        };
        var notice = OperatingSystem.IsWindows()
            ? "This closes BuildFinch and removes this version after verifying both installers. If the older install fails, setup tries to reinstall this version. Approve Windows prompts to finish."
            : "This closes BuildFinch and starts the verified previous release. Your data stays on this device.";
        var warning = Description(notice + " Packages come from GitHub. Older versions may lack fixes and may be unsigned.");
        Expander SectionPanel(string name, Control content) => new()
        {
            Header = name, Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Color(Palette.Surface), BorderBrush = Color(Line), CornerRadius = new(7)
        };
        return Stack(false, 10,
            SectionPanel("Update security", Stack(false, 9, report, strict,
                Description("GitHub updates always require a signed BuildFinch manifest. Publisher checks apply to Windows and macOS installers."))),
            SectionPanel("Update history", new ScrollViewer { Content = history, MaxHeight = 240 }),
            SectionPanel("Roll back to a previous version", updates.CanRollBack
                ? Stack(false, 12, warning, rollback)
                : Description("No compatible previous release is available.")), result, cancel);
    }

    async Task RollBack()
    {
        if (!updates.CanRollBack || Updating || downloads.Jobs.Count != 0 || closing || lifetime.IsCancellationRequested) return;
        var target = UpdateClient.PreviousRelease;
        var previousHistory = updateHistory;
        var original = update;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        transfer = source;
        rollingBack = true;
        rollbackStatus = "Checking recovery packages from GitHub…";
        var ct = source.Token;
        displayUpdate?.Invoke();
        bool handedOff = false, pending = false;
        async Task<UpdateAsset> Prepare(bool fallback)
        {
            var release = await updates.RecoveryPackage(fallback, ct);
            var asset = release.Asset!;
            rollbackStatus = $"Verifying version {release.Version}…";
            displayUpdate?.Invoke();
            var status = await updates.DownloadUpdate(release, configuration.Folder, new Progress<long>(), ct);
            ct.ThrowIfCancellationRequested();
            if (status != UpdateState.Ready) throw new InvalidDataException();
            if (await updateInstaller.CheckPublisher(asset, configuration.Folder, journal.Strict, ct) != UpdateState.Ready)
                throw new UnauthorizedAccessException();
            return asset;
        }
        try
        {
            var fallback = OperatingSystem.IsWindows() ? await Prepare(true) : null;
            var old = await Prepare(false);
            ct.ThrowIfCancellationRequested();
            if (downloads.Jobs.Count != 0 || closing) { rollbackStatus = "Finish build downloads before rollback."; return; }
            pending = SaveUpdateHistory(updateHistory with { Skip = AppPreferences.Version, Pending = target, RollbackFrom = AppPreferences.Version,
                RemindVersion = null, Until = null, Incomplete = null });
            if (!pending) { rollbackStatus = "Cannot save rollback state."; return; }
            journal.Record(target, UpdateEvent.RollbackStarted);
            rollbackStatus = $"Starting rollback to {target}…";
            update = new(UpdateState.Installing, target);
            IsEnabled = false;
            displayUpdate?.Invoke();
            var outcome = await updateInstaller.Install(old, configuration.Folder, ct, journal.Strict, fallback);
            if (outcome == UpdateState.Installing) { handedOff = true; Quit(); return; }
            rollbackStatus = "Rollback could not start. Your current installation was kept.";
        }
        catch (OperationCanceledException) { rollbackStatus = "Rollback canceled or timed out."; }
        catch (UnauthorizedAccessException) { rollbackStatus = "Rollback blocked. Check publisher policy and file permissions."; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or
            System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or
            UpdateRateLimitException or ArgumentException or NotSupportedException)
        { rollbackStatus = "Could not verify the recovery packages from GitHub. No installation was removed."; }
        finally
        {
            transfer = null;
            rollingBack = false;
            if (!handedOff && !lifetime.IsCancellationRequested)
            {
                update = original;
                if (pending) SaveUpdateHistory(previousHistory);
                journal.Record(target, ct.IsCancellationRequested ? UpdateEvent.Canceled : UpdateEvent.RollbackFailed);
                IsEnabled = true;
                displayUpdate?.Invoke();
            }
        }
    }
}
