using Avalonia.Controls;

namespace BuildFinch;

partial class MainWindow
{
    bool changingBuild;
    bool CanChangeBuild => !offline && !ProjectDenied && !changingBuild &&
        access.State == ProjectState.Online && access.Account?.Role is "Owner" or "Admin" or "Developer" or "Release Manager" or "Runner";

    void ConfirmBuild(Button from, string title, string description, bool cancel, Func<CancellationToken, Task> send)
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
                sessionLog.History.Record(cancel ? DiagnosticCode.BuildCanceled : DiagnosticCode.BuildRetried);
                feedback.Text = "Request accepted. Check Expo for the current build status.";
                if (projectPath == path && !lifetime.IsCancellationRequested) await Load(false);
            }
            catch (UnauthorizedAccessException)
            {
                sessionLog.History.Record(DiagnosticCode.AccessDenied);
                feedback.Text = "Expo denied the action. Check project permissions.";
            }
            catch (Exception)
            {
                if (!lifetime.IsCancellationRequested) sessionLog.History.Record(DiagnosticCode.BuildActionFailed);
                feedback.Text = "Could not confirm the result. Check Expo before trying again.";
            }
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
                cancel, ct => expo.ChangeBuild(scope, build, ct));
        };
        side.Children.Add(button);
    }
}
