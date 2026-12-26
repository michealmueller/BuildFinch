using Avalonia.Controls;

namespace QuantumOps;

partial class MainWindow
{
    readonly TextBlock startupProject = Description("");
    readonly Button pinProject = ActionButton("Make default");
    readonly Button resumeRecent = ActionButton("Use last opened");

    Control DefaultProjectPanel()
    {
        void Save(ExpoProject? choice)
        {
            if (!projects.Pin(choice))
            {
                startupProject.Text = "Could not save the default project. Check local storage.";
                return;
            }
            UpdateDefaultProject();
        }
        pinProject.Click += (_, _) => Save(selected);
        resumeRecent.Click += (_, _) => Save(null);
        var panel = Box(Stack(false, 12, Label("Default project", 18, Ink, true),
            startupProject, Stack(true, 8, pinProject, resumeRecent)), "White", new(20), 12);
        panel.IsVisible = api is ExpoClient;
        return panel;
    }

    void UpdateDefaultProject()
    {
        var pinned = projects.Default;
        startupProject.Text = sessionOnly ? "Project preferences require a saved token." :
            (pinned == null ? "Startup uses the last project you opened." : $"Startup opens {pinned.Label}.") +
            $" Current project · {selected.Label}";
        pinProject.IsEnabled = !sessionOnly && selected.Id != "" && selected.Id != pinned?.Id;
        resumeRecent.IsEnabled = !sessionOnly && pinned != null;
    }
}
