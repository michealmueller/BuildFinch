using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BuildFinch;

partial class MainWindow
{
    readonly ICredentialStore? vault;
    readonly ContentControl sessionWarning = new();
    readonly TextBlock credentialInfo = new() { Foreground = Color(Muted), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    static readonly bool IsFlatpak = OperatingSystem.IsLinux() && File.Exists("/.flatpak-info");
    static string VaultName => PrivateSession.Enabled ? "session memory" : OperatingSystem.IsWindows() ? "Windows Credential Manager" :
        OperatingSystem.IsMacOS() ? "macOS Keychain" : IsFlatpak ? "the desktop Secret portal" : "Linux Secret Service";

    async Task<bool> ForgetToken()
    {
        if (vault == null) return false;
        try { await Task.Run(vault.Forget); projects.Forget(); return true; }
        catch { return false; }
    }

    async Task ConnectExpo(ExpoClient expo, ContentControl host, Action openWorkspace)
    {
        ArgumentNullException.ThrowIfNull(vault);
        var input = new TextBox { Watermark = "Paste your Expo access token", PasswordChar = '●',
            IsUndoEnabled = false, CornerRadius = new(7), Padding = new(12, 10) };
        Avalonia.Automation.AutomationProperties.SetName(input, "Expo access token");
        var connect = ActionButton("Connect to Expo", primary: true);
        connect.IsDefault = true;
        var getToken = ActionButton("Get a token");
        var retry = ActionButton("Retry saved token");
        var forget = ActionButton("Forget token");
        var savedActions = Stack(true, 10, retry, forget);
        savedActions.IsVisible = false;
        var feedback = new TextBlock { Text = "Looking for a saved token…", TextWrapping = TextWrapping.Wrap,
            Foreground = Color(Muted), FontSize = 14, LineHeight = 20 };
        string? manualProject = null;
        var chooseProject = ActionButton("Choose project");
        var selectedLabel = Label(selected.Label, 14, Ink, true);
        var form = Stack(false, 15, LineUp("*,Auto", selectedLabel, chooseProject), Label("Expo access token", 14, Ink, true), input,
            new TextBlock { Text = $"After verifying project access, BuildFinch saves this token in {VaultName}. Remove it anytime in Settings.",
                TextWrapping = TextWrapping.Wrap, Foreground = Color(Muted), FontSize = 13, LineHeight = 19 },
            Stack(true, 10, connect, getToken), savedActions);
        form.IsVisible = false;
        var home = ActionButton(BackToHub);
        var content = Stack(false, 18, home, Label("Connect to Expo", 28, Ink, true), form, feedback);
        var card = Box(content, "White", new(34), 16);
        card.Width = 506;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.Margin = new(20);

        var loginPanel = new ScrollViewer { Content = card, VerticalContentAlignment = VerticalAlignment.Center };
        var container = new Grid { Children = { loginPanel } };
        home.Click += (_, _) =>
        {
            input.Clear();
            navigate(Section.Home);
        };
        container.DetachedFromVisualTree += (_, _) => input.Clear();
        void Prompt(string message, bool error = false)
        {
            if (hideOnLogin) RestoreFromTray();
            sidebar.IsEnabled = home.IsEnabled = form.IsVisible = form.IsEnabled = true;
            feedback.Text = message;
            feedback.Foreground = Color(error ? "#AC3041" : Muted);
            input.Focus();
        }

        async Task Start(bool restore, string? chosenId = null, string? supplied = null)
        {
            if (!form.IsEnabled || lifetime.IsCancellationRequested) return;
            sidebar.IsEnabled = home.IsEnabled = form.IsEnabled = false;
            var value = supplied ?? input.Text?.Trim();
            input.Clear();
            if (restore && supplied == null)
            {
                try { value = await Task.Run(vault.Read); }
                catch
                {
                    sessionLog.History.Record(DiagnosticCode.CredentialReadFailed);
                    Prompt(IsFlatpak
                        ? "Secret portal unavailable. Unlock your desktop keyring or enter a token for this session."
                        : $"Could not open {VaultName}. Unlock it or enter your token for this session.", true);
                    savedActions.IsVisible = true;
                    return;
                }
                savedActions.IsVisible = !string.IsNullOrWhiteSpace(value);
            }
            if (lifetime.IsCancellationRequested) return;
            if (string.IsNullOrWhiteSpace(value))
            {
                selected = ExpoProject.Unselected;
                selectedLabel.Text = "Find projects with your token";
                Prompt("Use a personal token with access to your Expo projects.");
                return;
            }
            feedback.Foreground = Color(Muted);
            if (chosenId != null)
                selected = projects.Recent().FirstOrDefault(p => p.Id == chosenId) ?? new(chosenId, chosenId, null);
            else if (!restore || selected.Id == "")
            {
                selected = ExpoProject.Unselected;
                feedback.Text = "Finding your Expo projects…";
                ExpoProject[] available;
                try { available = await expo.Discover(lifetime.Token, value); }
                catch (Exception error)
                {
                    if (lifetime.IsCancellationRequested) return;
                    sessionLog.Connection(error);
                    Prompt(ExpoFailure.Network(error) ? "Cannot reach Expo. Check your connection and try again." :
                        "Cannot list projects. Check your token or choose a project by ID.", true);
                    return;
                }
                if (lifetime.IsCancellationRequested) return;
                if (available.Length != 1)
                {
                    form.IsEnabled = true;
                    if (hideOnLogin) RestoreFromTray();
                    Pick(value, restore, available);
                    value = null;
                    return;
                }
                selected = available[0];
            }
            selectedLabel.Text = selected.Label;
            feedback.Text = "Checking project access…";
            Page? page = null;
            CachedCatalog? cached = null;
            cache = new(projects.Folder(selected.Id));
            try { page = await expo.Connect(value, lifetime.Token, selected.Id); }
            catch (Exception ex) when (restore && configuration.Value.CacheBuilds &&
                !lifetime.IsCancellationRequested && ExpoFailure.Network(ex) &&
                (cached = cache.Read(ExpoClient.Key(selected.Id))) != null)
            {
                expo.RetryWithSavedCredential(value, selected.Id);
            }
            catch (Exception ex)
            {
                if (lifetime.IsCancellationRequested) return;
                sessionLog.Connection(ex);
                if (restore && (ExpoFailure.Denied(ex) || ex is InvalidDataException)) cache.Clear();
                Prompt(ex switch
                {
                    ArgumentException => "Check the token format and try again.",
                    _ when ExpoFailure.Denied(ex) => "Expo denied project access. Check your token or choose another project.",
                    OperationCanceledException => "Expo timed out. Check your connection and try again.",
                    _ when ExpoFailure.Network(ex) => "Cannot reach Expo. Check your connection and try again.",
                    _ => "Could not load builds. Check your token and project access, then try again."
                }, true);
                return;
            }

            credentialInfo.Text = $"Connected directly to Expo. Token saved in {VaultName}.";
            if (!restore)
            {
                projects.Forget();
                try { await Task.Run(() => vault.Save(value)); }
                catch
                {
                    sessionLog.History.Record(DiagnosticCode.CredentialSaveFailed);
                    credentialInfo.Text = $"Connected for this session only. Unable to save the new token in {VaultName}.";
                    sessionOnly = true;
                }
            }
            value = null;
            if (lifetime.IsCancellationRequested) return;
            if (sessionOnly)
            {
                var warning = Box(Label("Session only   ·   Your token could not be saved. See Settings for details.",
                    14, "#98362D"), "#FFECE6", new(30, 10));
                sessionWarning.Content = warning;
            }
            sidebar.IsEnabled = true;
            UseProject(expo, page);
            openWorkspace();
            ConfigureTimer();
            await Load(false, initial: page, cached: cached);
            FinishStartup();
            UpdateDiagnostics();
        }

        void Pick(string? pending, bool restore, ExpoProject[]? initial)
        {
            manualProject = null;
            selectedLabel.Text = "Find projects with your token";
            var back = ActionButton("Back");
            var pickerCard = Box(new Grid(), "White", new(24), 14);
            pickerCard.Width = 710;
            pickerCard.MaxHeight = 600;
            pickerCard.Margin = new(20);
            void Return()
            {
                ClosePicker();
                container.Children.Remove(pickerCard);
                loginPanel.IsVisible = true;
            }
            back.Click += (_, _) =>
            {
                pending = null;
                Return();
                Prompt("Use a personal token or choose a project by ID.");
            };
            async Task<string?> Credential()
            {
                if (pending != null) return pending;
                if (!string.IsNullOrWhiteSpace(input.Text)) return input.Text;
                return savedActions.IsVisible ? await Task.Run(vault.Read) : null;
            }
            pickerCard.Child = ProjectPicker(expo, Credential, back, async (id, _) =>
            {
                Return();
                if (pending != null)
                {
                    var token = pending;
                    pending = null;
                    await Start(restore, id, token);
                }
                else if (savedActions.IsVisible && string.IsNullOrWhiteSpace(input.Text)) await Start(true, id);
                else if (!string.IsNullOrWhiteSpace(input.Text)) await Start(false, id);
                else
                {
                    manualProject = id;
                    selected = new(id, id, null);
                    selectedLabel.Text = selected.Label;
                    Prompt("Enter your Expo token to open this project.");
                }
                return null;
            }, initial);
            sidebar.IsEnabled = false;
            loginPanel.IsVisible = false;
            container.Children.Add(pickerCard);
        }
        chooseProject.Click += (_, _) => Pick(null, false, null);
        connect.Click += async (_, _) => await Start(false, manualProject);
        retry.Click += async (_, _) => await Start(true);
        forget.Click += async (_, _) =>
        {
            sidebar.IsEnabled = home.IsEnabled = form.IsEnabled = false;
            input.Clear();
            if (await ForgetToken())
            {
                savedActions.IsVisible = false;
                manualProject = null;
                selected = ExpoProject.Unselected;
                selectedLabel.Text = selected.Label;
                Prompt("Saved token removed. Enter a new token to connect.");
            }
            else Prompt($"Unable to forget the token. Unlock {VaultName} and try again.", true);
        };
        getToken.Click += async (_, _) =>
        {
            try
            {
                if (await Launcher.LaunchUriAsync(new Uri("https://expo.dev/settings/access-tokens"))) return;
            }
            catch { }
            Prompt("Open expo.dev/settings/access-tokens in your browser.");
        };
        host.Content = container;
        await Start(true);
    }

    bool sessionOnly;
}
