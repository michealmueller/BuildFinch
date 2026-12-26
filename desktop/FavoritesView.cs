using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace QuantumOps;

partial class MainWindow
{
    readonly TextBox favoriteSearch = new() { Watermark = "Search favorites", MaxLength = 128, CornerRadius = new(7) };
    readonly ComboBox favoritePlatform = Filter(150, "All platforms", "Android", "iOS");
    readonly ComboBox favoriteEnvironment = Filter(180, ["All environments", .. AlertSettings.Environments]);
    readonly TextBlock favoriteCount = Label("", 13, Muted);
    readonly StackPanel favoriteRows = new();
    readonly ScrollViewer favoriteScroll = new();
    readonly Button favoritesRefresh = ActionButton("Refresh");

    static Border BuildTable(ScrollViewer viewer, StackPanel items)
    {
        TextBlock Caption(string title) => Label(title, 12, Muted, true);
        var actions = Caption("ACTIONS");
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var headings = Box(LineUp(Columns, Caption("PLATFORM / VERSION"), Caption("PROFILE"),
            Caption("STATUS"), Caption("CREATED"), actions), "#F8FAFD", new(19, 14));
        viewer.Content = items;
        DockPanel.SetDock(headings, Dock.Top);
        var card = Box(new DockPanel { Children = { headings, viewer } }, "White", new(0), 12);
        card.BorderBrush = Color(Line);
        card.BorderThickness = new(1);
        card.ClipToBounds = true;
        return card;
    }

    Control SetupFavorites()
    {
        var reset = ActionButton("Clear filters");
        reset.Click += (_, _) => ResetFavorites();
        favoritesRefresh.Click += async (_, _) => await Load(false);
        favoritesRefresh.Bind(IsEnabledProperty, refresh.GetObservable(IsEnabledProperty));
        AutomationProperties.SetName(favoriteSearch, "Search favorites");
        AutomationProperties.SetName(favoritePlatform, "Favorites platform");
        AutomationProperties.SetName(favoriteEnvironment, "Favorites environment");
        var header = Stack(false, 16,
            LineUp("*,Auto,Auto", Label("Favorites", 29, Ink, true), favoriteCount, favoritesRefresh),
            LineUp("*,Auto,Auto,Auto", favoriteSearch, favoritePlatform, favoriteEnvironment, reset));
        header.Margin = new(0, 21, 0, 16);
        DockPanel.SetDock(header, Dock.Top);
        var feedback = Label("", 13, Muted);
        feedback.Bind(TextBlock.TextProperty, notice.GetObservable(TextBlock.TextProperty));
        feedback.Height = 64;
        DockPanel.SetDock(feedback, Dock.Bottom);
        void FilterChanged()
        {
            favoriteScroll.Offset = default;
            if (current == Section.Favorites) DrawFavorites();
        }
        favoriteSearch.TextChanged += (_, _) => FilterChanged();
        favoritePlatform.SelectionChanged += (_, _) => FilterChanged();
        favoriteEnvironment.SelectionChanged += (_, _) => FilterChanged();
        return new DockPanel { Margin = new(30, 0),
            Children = { header, feedback, BuildTable(favoriteScroll, favoriteRows) } };
    }

    void ResetFavorites()
    {
        favoriteSearch.Text = "";
        favoritePlatform.SelectedIndex = favoriteEnvironment.SelectedIndex = 0;
        favoriteScroll.Offset = default;
    }

    async Task FetchFavorites()
    {
        if (busy || offline || closing || path.Length == 0 || starred.Count == 0) return;
        busy = true;
        try
        {
            await LoadOlderFavorites();
            if (!lifetime.IsCancellationRequested) SaveCatalog();
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or OperationCanceledException)
        {
            notice.Text = "Could not load older favorites. Try Refresh.";
        }
        finally { busy = false; onlyFavorites.IsEnabled = refresh.IsEnabled = true; }
    }

    void DrawFavorites()
    {
        favoriteRows.Children.Clear();
        var saved = builds.Concat(older).DistinctBy(b => b.Id).Where(b => starred.Contains(b.Id))
            .OrderByDescending(b => b.CreatedAt).ToArray();
        foreach (var b in saved)
        {
            if (favoritePlatform.SelectedIndex > 0 && b.PlatformName != (string?)favoritePlatform.SelectedItem) continue;
            if (favoriteEnvironment.SelectedIndex > 0 && b.EnvironmentName != (string?)favoriteEnvironment.SelectedItem) continue;
            if (!$"{b.AppVersion} {b.AppBuildVersion} {b.BuildProfile} {b.Id}".Contains(
                favoriteSearch.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) continue;
            favoriteRows.Children.Add(Row(b));
        }
        var missing = starred.Count - saved.Length;
        favoriteCount.Text = $"{favoriteRows.Children.Count} of {starred.Count} favorites" +
            (missing > 0 ? $"   ·   {missing} unavailable" : "");
        if (favoriteRows.Children.Count == 0)
        {
            var hint = starred.Count == 0 ? "Star a build on the Builds page to save it here." :
                saved.Length == 0 ? offline ? "No favorites in the offline catalog. Refresh to reconnect." :
                "Saved builds unavailable. Try Refresh." : "No matching favorites. Try clearing filters.";
            var browse = ActionButton("Browse builds");
            browse.Click += (_, _) => navigate(Section.Builds);
            favoriteRows.Children.Add(Box(LineUp("*,Auto", Label(hint, 15, Muted), browse), "White", new(22)));
        }
    }
}
