using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace QuantumOps;

partial class MainWindow
{
    bool changingBuild;
    bool CanChangeBuild => !offline && !ProjectDenied && !changingBuild &&
        access.State == ProjectState.Online && access.Account?.Role is "Owner" or "Admin" or "Developer" or "Release Manager" or "Runner";

    void ConfirmBuild(Button from, string title, string description, Func<CancellationToken, Task> send)
    {
        var projectPath = path;
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        var confirm = ActionButton("Confirm " + title.ToLowerInvariant(), primary: true);
        var feedback = Description("");
        confirm.Click += async (_, _) =>
        {
            if (!CanChangeBuild || projectPath != path || busy)
            {
                feedback.Text = "Wait for refresh and check project permissions.";
                return;
            }
            changingBuild = true;
            confirm.IsEnabled = false;
            feedback.Text = "Sending request. Closing this window will not undo it.";
            try
            {
                await send(lifetime.Token);
                feedback.Text = "Request accepted. Check Expo for the current build status.";
                if (projectPath == path && !lifetime.IsCancellationRequested) await Load(false);
            }
            catch (UnauthorizedAccessException) { feedback.Text = "Expo denied the action. Check project permissions."; }
            catch (Exception) { feedback.Text = "Could not confirm the result. Check Expo before trying again."; }
            finally
            {
                changingBuild = false;
                if (current == Section.Dashboard && !lifetime.IsCancellationRequested) DrawDashboard();
            }
        };
        ShowOverlay(new ScrollViewer { Content = Stack(false, 12,
            LineUp("*,Auto", Label(title, 22, Ink, true), close), Description(selected.Label),
            Description(description), confirm, feedback) }, close, from, 650);
    }

    void BuildAction(StackPanel side, ExpoClient expo, Build build, Button from)
    {
        var operation = ExpoClient.Operation(build.Platform, build.Status);
        if (operation == null) return;
        var cancel = operation == "cancelBuild";
        var title = cancel ? "Cancel build" : "Retry build";
        var button = ActionButton(title);
        button.IsEnabled = CanChangeBuild;
        var scope = path;
        button.Click += (_, _) =>
        {
            if (scope != path) return;
            HideDetails();
            ConfirmBuild(from, title, $"{build.PlatformName} · {build.BuildProfile} · {build.Id}\n" +
                (cancel ? "Stop this build on Expo? This cannot be undone." :
                "Retry the original build on Expo? This can consume credits or incur charges."),
                ct => expo.ChangeBuild(scope, build, ct));
        };
        side.Children.Add(button);
    }

    void StartBuild(Button from)
    {
        var projectId = selected.Id;
        var close = ActionButton("Close");
        close.Click += (_, _) => HideDetails();
        EasTool? tool;
        try { tool = EasTool.Find(); }
        catch (Exception) { tool = null; }
        var choose = ActionButton("Choose project folder");
        choose.IsEnabled = tool != null;
        var status = Description(tool == null ? "Install Node and global eas-cli on PATH, then restart QuantumOps." :
            "Choose a trusted folder with a matching static Expo project ID in app.json and build profiles in eas.json.");
        var platform = Filter(150, "Android", "iOS");
        var profile = new ComboBox { Width = 220 };
        var review = ActionButton("Review build", primary: true);
        review.IsEnabled = false;
        string? folder = null;
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = review.IsEnabled = false;
            try
            {
                var choices = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Trusted Expo project" });
                using var choice = choices.FirstOrDefault();
                if (choice?.TryGetLocalPath() is not { } root) return;
                var names = EasTool.Profiles(root, projectId);
                if (names.Length == 0) throw new InvalidDataException();
                folder = root;
                profile.ItemsSource = names;
                profile.SelectedIndex = 0;
                status.Text = root;
                review.IsEnabled = true;
            }
            catch (Exception) { status.Text = "Check app.json, the project ID and eas.json. Dynamic configs are unsupported."; }
            finally { choose.IsEnabled = true; }
        };
        review.Click += (_, _) =>
        {
            if (projectId != selected.Id || folder == null || tool == null || profile.SelectedItem is not string name) return;
            var os = platform.SelectedIndex == 0 ? "android" : "ios";
            HideDetails();
            ConfirmBuild(from, "Start build", $"{os} · {name}\n{folder}\n{tool.Node}\n{tool.Script}\n" +
                "Only continue if you trust this project and CLI. EAS can run project code, upload local sources and incur charges. It uses your separate EAS login.",
                ct => tool.Submit(folder, projectId, os, name, ct));
        };
        ShowOverlay(Stack(false, 12, LineUp("*,Auto", Label("Start build", 22, Ink, true), close),
            choose, status, Stack(true, 10, platform, profile), review), close, from, 650);
    }
}
