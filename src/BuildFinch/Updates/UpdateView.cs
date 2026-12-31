using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace BuildFinch;

partial class MainWindow
{
    readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromDays(1) };
    readonly UpdateClient updates;
    readonly LocalFile<string> sourceFile;
    string updateSource;
    UpdateResult update = new(UpdateState.Unconfigured);
    Action? displayUpdate;
    readonly DispatcherTimer reminderTimer = new();
    readonly UpdateInstaller updateInstaller;
    readonly LocalFile<UpdateHistory> updateHistoryFile;
    UpdateHistory updateHistory;
    CancellationTokenSource? transfer;
    Action? refreshUpdateControls;
    long received;
    string? recovery;
    bool failedHandoff;
    bool Updating => rollingBack || update.State is UpdateState.Downloading or UpdateState.Installing or UpdateState.Checking;

    void RecoverUpdates()
    {
        if (AppPreferences.ExternalUpdates) return;
        var state = updateHistory.Recovery(Version.Parse(AppPreferences.Version));
        if (state == UpdateState.Unconfigured) return;
        failedHandoff = state == UpdateState.InstallFailed;
        recovery = state == UpdateState.Installed
            ? $"BuildFinch {AppPreferences.Version} installed successfully."
            : new UpdateResult(state).Message;
        if (updateHistory.Incomplete != null) UpdateClient.CleanInterrupted(configuration.Folder, updateHistory.Incomplete);
        sessionLog.Update(state);
        SaveUpdateHistory(updateHistory with { Incomplete = null, Pending = null, RollbackFrom = null });
    }

    bool SaveUpdateHistory(UpdateHistory history)
    {
        if (!updateHistoryFile.Save(history)) return false;
        updateHistory = history;
        return true;
    }

    void ScheduleUpdates(bool checkNow)
    {
        if (AppPreferences.ExternalUpdates) return;
        updateTimer.Stop();
        reminderTimer.Stop();
        var interval = UpdateHistory.Interval(configuration.Value);
        if (lifetime.IsCancellationRequested || interval == TimeSpan.Zero || updateSource.Length == 0) return;
        updateTimer.Interval = interval;
        updateTimer.Start();
        if (updateSource == UpdateClient.GitHub && updateHistory.Until is {} due && due > DateTimeOffset.UtcNow)
        {
            reminderTimer.Interval = TimeSpan.FromSeconds(Math.Clamp((due - DateTimeOffset.UtcNow).TotalSeconds, 1, 86400));
            reminderTimer.Start();
        }
        if (checkNow) _ = CheckUpdates();
    }

    void SetUpdate(UpdateResult result)
    {
        if (lifetime.IsCancellationRequested) return;
        update = result;
        RecordUpdate(result);
        if (result.State == UpdateState.Checking) sessionLog.History.Record(DiagnosticCode.CheckUpdates);
        else sessionLog.Update(result.State);
        UpdateNavigation();
        displayUpdate?.Invoke();
        UpdateDiagnostics();
    }

    async Task CheckUpdates(bool manual = false)
    {
        if (AppPreferences.ExternalUpdates || Updating || lifetime.IsCancellationRequested) return;
        SetUpdate(new(UpdateState.Checking));
        try
        {
            var result = await updates.Check(updateSource, UpdateClient.Platform, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            if (result.Asset != null)
            {
                var decision = updateHistory.Decision(result.Version!, DateTimeOffset.UtcNow);
                if (!manual && decision != UpdateState.Available)
                {
                    SetUpdate(new(decision, result.Version));
                    return;
                }
                if (manual && decision != UpdateState.Available)
                {
                    SaveUpdateHistory(updateHistory with { Skip = null, RemindVersion = null, Until = null });
                    reminderTimer.Stop();
                }
            }
            SetUpdate(result);
            if (result.Asset != null && (configuration.Value.DownloadUpdates && configuration.Value.AutoUpdates ||
                File.Exists(UpdateClient.PackagePath(configuration.Folder, result.Asset))))
                await FetchUpdate(false, cacheOnly: !configuration.Value.DownloadUpdates || !configuration.Value.AutoUpdates);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    async Task FetchUpdate(bool restart, bool cacheOnly = false)
    {
        if (Updating || update.Asset == null || lifetime.IsCancellationRequested) return;
        if (!cacheOnly) recovery = null;
        if (update.State != UpdateState.Ready)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            transfer = cancellation;
            received = 0;
            publisher = PublisherStatus.NotChecked;
            packageCheck = "Checking";
            SaveUpdateHistory(updateHistory with { Incomplete = update.Version });
            SetUpdate(update with { State = UpdateState.Downloading });
            var progress = new Progress<long>(bytes =>
            {
                if (transfer != cancellation || lifetime.IsCancellationRequested) return;
                received = bytes;
                displayUpdate?.Invoke();
            });
            var outcome = await updates.DownloadUpdate(update, configuration.Folder, progress, cancellation.Token, cacheOnly);
            packageCheck = outcome == UpdateState.Ready ? "Verified" : "Not verified";
            if (outcome == UpdateState.Ready)
            {
                try
                {
                    outcome = await updateInstaller.CheckPublisher(update.Asset!, configuration.Folder, journal.Strict, cancellation.Token);
                    publisher = updateInstaller.LastPublisher;
                }
                catch (OperationCanceledException) { outcome = UpdateState.Canceled; }
            }
            transfer = null;
            if (lifetime.IsCancellationRequested) return;
            SaveUpdateHistory(updateHistory with { Incomplete = null });
            SetUpdate(update with { State = cancellation.IsCancellationRequested ? UpdateState.Canceled : outcome });
        }
        if (!restart || update.State != UpdateState.Ready || downloads.Jobs.Count > 0 || closing) return;
        if (!SaveUpdateHistory(updateHistory with { Pending = update.Version, RollbackFrom = null })) { displayUpdate?.Invoke(); return; }
        SetUpdate(update with { State = UpdateState.Installing });
        IsEnabled = false;
        var installed = await updateInstaller.Install(update.Asset!, configuration.Folder, lifetime.Token, journal.Strict);
        publisher = updateInstaller.LastPublisher;
        if (installed == UpdateState.Installing) { Quit(); return; }
        IsEnabled = true;
        SaveUpdateHistory(updateHistory with { Pending = null });
        SetUpdate(update with { State = installed });
    }

    static readonly Lazy<Bitmap> Signature = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://BuildFinch/Updates/Signature.png"));
        return new Bitmap(stream);
    });

    static string PackageSummary(UpdateAsset asset)
    {
        var platform = asset.Platform switch
        {
            "win-x64" => "Windows x64", "linux-x64" => "Linux x64",
            "osx-arm64" => "macOS Apple silicon", "osx-x64" => "macOS Intel",
            _ => asset.Platform
        };
        return $"{platform}  ·  {TransferProgress.Size(asset.Size)}  ·  GitHub Releases";
    }

    Control UpdatePanel()
    {
        var banner = new Image { Source = Signature.Value, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(banner, "BuildFinch software updates");
        var title = Label("Software updates", 21, Ink, true);
        title.TextWrapping = TextWrapping.Wrap;
        var verified = Stack(true, 7,
            Glyph("M12 1 L21 5 V11 Q21 18 12 23 Q3 18 3 11 V5 Z M8 11 L6.5 12.5 L11 17 L18 9 L16.5 7.5 L11 14 Z", "#087253", 17),
            Label("Verified download", 13, "#087253", true));
        var summary = Description("");
        var trust = Description("");
        var security = UpdateSecurityPanel(out var refreshSecurity);
        var source = new TextBox { Text = updateSource, Watermark = "HTTPS address or shared folder", MaxLength = 2048 };
        var browse = ActionButton("Browse");
        var github = ActionButton("Use GitHub");
        var checkNow = ActionButton("Save & check");
        var check = ActionButton("Check for updates");
        var get = ActionButton("Get update");
        var status = Description("");
        void ShowError(string? message)
        {
            status.Text = message;
            status.IsVisible = true;
        }
        var manual = ActionButton("Open GitHub release");
        manual.Click += async (_, _) =>
        {
            try { if (await openUri(new Uri("https://github.com/michealmueller/BuildFinch/releases/latest"))) return; }
            catch { }
            ShowError("Could not open GitHub.");
        };
        var warning = Description("");
        var notes = Description("");
        var download = ActionButton("Download update");
        var install = ActionButton("Update & Restart", primary: true);
        var cancelUpdate = ActionButton("Cancel download");
        var later = ActionButton("Remind me tomorrow");
        later.BorderThickness = new(0);
        later.Padding = new(4, 8);
        var skip = ActionButton("Skip version");
        var releaseNotes = new Expander { HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Color(Palette.Surface), BorderBrush = Color(Line), CornerRadius = new(7),
            Content = Stack(false, 10, new ScrollViewer { MaxHeight = 160, Content = notes }, skip) };
        var progress = new ProgressBar { Height = 8, Maximum = 100, Foreground = Color(Palette.Mint),
            Background = Color(Line), CornerRadius = new(4) };
        AutomationProperties.SetName(progress, "Update progress");
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8,
            Children = { cancelUpdate, download, get, manual, check } };
        install.HorizontalAlignment = HorizontalAlignment.Right;
        var decision = LineUp("*,Auto", later, install);
        var schedule = Filter(128, "Daily", "Weekly", "Manual");
        var automatic = new CheckBox { Content = "Auto-download updates" };
        var changing = false;
        refreshUpdateControls = () =>
        {
            changing = true;
            var options = configuration.Value;
            schedule.SelectedIndex = !options.AutoUpdates ? 2 : options.WeeklyUpdates ? 1 : 0;
            automatic.IsChecked = options.DownloadUpdates;
            changing = false;
        };
        refreshUpdateControls();
        schedule.SelectionChanged += (_, _) =>
        {
            if (changing || schedule.SelectedIndex < 0) return;
            configuration.Save(configuration.Value with { AutoUpdates = schedule.SelectedIndex != 2, WeeklyUpdates = schedule.SelectedIndex == 1 });
            ScheduleUpdates(true);
            displayUpdate?.Invoke();
        };
        automatic.IsCheckedChanged += async (_, _) =>
        {
            if (changing) return;
            configuration.Save(configuration.Value with { DownloadUpdates = automatic.IsChecked == true });
            displayUpdate?.Invoke();
            if (configuration.Value is { AutoUpdates: true, DownloadUpdates: true } &&
                source.Text == updateSource && updateSource == UpdateClient.GitHub &&
                update is { State: UpdateState.Available, Asset: not null })
                await FetchUpdate(false);
        };
        browse.Click += async (_, _) =>
        {
            try
            {
                using var folder = (await StorageProvider.OpenFolderPickerAsync(new() { Title = "Release folder" })).FirstOrDefault();
                if (folder?.TryGetLocalPath() is { } selected) source.Text = selected;
            }
            catch { ShowError("Cannot open the folder picker."); }
        };
        github.Click += (_, _) => source.Text = UpdateClient.GitHub;
        void Display()
        {
            refreshSecurity();
            var saved = source.Text == updateSource;
            var signed = saved && update.Asset != null;
            var fetching = update.State == UpdateState.Downloading;
            var ready = signed && update.State == UpdateState.Ready;
            var installing = update.State == UpdateState.Installing;
            verified.IsVisible = ready;
            title.Text = !saved ? "Update source" : ready ? $"BuildFinch {update.Version} is ready"
                : installing ? $"Installing BuildFinch {update.Version}"
                : fetching ? $"Downloading BuildFinch {update.Version}" : "Software updates";
            summary.Text = signed ? PackageSummary(update.Asset!) : "";
            summary.IsVisible = signed;
            bool noPin = signed && update.Asset!.Publisher == null && update.Asset.Platform != "linux-x64";
            trust.IsVisible = signed && (publisher != PublisherStatus.NotChecked || noPin);
            trust.Text = noPin && publisher == PublisherStatus.NotChecked
                ? "No OS publisher listed for this installer." : PublisherCheck.Describe(publisher);
            trust.Foreground = Color(publisher == PublisherStatus.Verified ? "#087253" :
                publisher == PublisherStatus.NotApplicable ? Muted : "#AC3041");
            check.IsVisible = saved && !signed && !Updating && updateSource.Length > 0 && update.State != UpdateState.Available;
            source.IsEnabled = browse.IsEnabled = github.IsEnabled = schedule.IsEnabled = checkNow.IsEnabled = !Updating;
            automatic.IsVisible = source.Text == UpdateClient.GitHub;
            automatic.IsEnabled = !Updating && configuration.Value.AutoUpdates;
            manual.IsVisible = saved && updateSource == UpdateClient.GitHub &&
                (update.State == UpdateState.InstallFailed || failedHandoff && recovery != null && !ready);
            get.IsVisible = saved && !signed && update.State == UpdateState.Available;
            download.IsVisible = signed && !Updating && update.State != UpdateState.Ready;
            install.IsVisible = signed && !Updating && update.State is UpdateState.Ready or UpdateState.Available or UpdateState.InstallFailed;
            install.IsEnabled = downloads.Jobs.Count == 0;
            later.IsVisible = signed && !Updating && configuration.Value.AutoUpdates;
            decision.IsVisible = later.IsVisible || install.IsVisible;
            skip.IsVisible = signed && !Updating;
            cancelUpdate.IsVisible = fetching;
            progress.IsVisible = fetching || installing || update.State == UpdateState.Checking;
            progress.IsIndeterminate = installing || update.State == UpdateState.Checking;
            progress.Value = fetching ? received * 100d / update.Asset!.Size : 0;
            actions.IsVisible = actions.Children.Any(c => c.IsVisible);
            notes.IsVisible = !string.IsNullOrWhiteSpace(update.Notes);
            releaseNotes.IsVisible = signed && (notes.IsVisible || skip.IsVisible);
            releaseNotes.Header = notes.IsVisible ? $"What's new in {update.Version}" : $"Version {update.Version} options";
            notes.Text = update.Notes ?? "";
            status.Text = !saved ? "Save to apply this source." : fetching ?
                $"{progress.Value:F0}% of {TransferProgress.Size(update.Asset!.Size)}" :
                installing ? "BuildFinch will reopen after setup finishes." :
                ready ? "" :
                update.State == UpdateState.Unconfigured && updateSource.Length > 0 ? "Ready to check for updates." : update.Message;
            status.IsVisible = status.Text?.Length > 0;
            warning.Text = configuration.Warning ?? updateHistoryFile.Warning ?? journal.Warning ?? recovery ??
                (signed && !install.IsEnabled ? "Finish or cancel your build downloads before restarting." : "");
            warning.IsVisible = warning.Text?.Length > 0;
        }
        displayUpdate = Display;
        check.Click += async (_, _) => await CheckUpdates(true);
        source.TextChanged += (_, _) => Display();
        checkNow.Click += async (_, _) =>
        {
            var next = source.Text?.Trim() ?? "";
            if (next.Length > 0 && !UpdateClient.Valid(next))
            {
                ShowError("Enter GitHub, an absolute folder path or an HTTPS directory without credentials, query or fragment.");
                return;
            }
            if (!sourceFile.Save(next)) { ShowError(sourceFile.Warning); return; }
            updateSource = next;
            source.Text = next;
            ScheduleUpdates(false);
            if (next.Length > 0) await CheckUpdates(true);
            else SetUpdate(new(UpdateState.Unconfigured));
        };
        get.Click += async (_, _) =>
        {
            try
            {
                if (update.Package != null && await openUri(update.Package)) return;
                if (update.Folder != null && await Launcher.LaunchDirectoryInfoAsync(new(update.Folder))) return;
            }
            catch { }
            status.Text = "Could not open the release. Check your browser or folder access.";
        };
        download.Click += async (_, _) => await FetchUpdate(false);
        install.Click += async (_, _) => await FetchUpdate(true);
        cancelUpdate.Click += (_, _) => transfer?.Cancel();
        void Dismiss(bool defer)
        {
            if (!SaveUpdateHistory(defer ? new(RemindVersion: update.Version, Until: DateTimeOffset.UtcNow.AddDays(1))
                    : new(Skip: update.Version))) { Display(); return; }
            ScheduleUpdates(false);
            SetUpdate(new(defer ? UpdateState.Deferred : UpdateState.Skipped, update.Version));
        }
        later.Click += (_, _) => Dismiss(true);
        skip.Click += (_, _) => Dismiss(false);
        Display();
        var preferences = new Expander
        {
            Header = "Update settings", HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Color(Palette.Surface), BorderBrush = Color(Line), CornerRadius = new(7),
            IsExpanded = updateSource.Length == 0,
            Content = Stack(false, 10, LineUp("*,Auto", Description("Check for updates"), schedule), automatic,
                LineUp("*,Auto", source, browse), Stack(true, 8, github, checkNow),
                Description("GitHub checks the latest stable release. Installation requires your approval. Custom HTTPS and folder sources open manually."))
        };
        var body = Box(Stack(false, 14, Stack(false, 7, verified, title, summary, trust, status), progress,
            warning, releaseNotes, actions, decision, preferences, security), "White", new(20));
        return new Border { CornerRadius = new(14), ClipToBounds = true, Background = Color(Palette.Surface),
            Child = Stack(false, 0, banner, body) };
    }
}
