using Avalonia.Controls;

namespace QuantumOps;

partial class MainWindow
{
    ProjectAccess access = new(ProjectState.Pending);
    readonly Border permissionsCard = new();

    void DrawPermissions()
    {
        if (api is not ExpoClient) return;
        Control Row(string name, string status, bool allowed, bool restricted)
        {
            var background = allowed ? "#E1F7EE" : restricted ? "#FFECE6" : "#EFF2F6";
            var foreground = allowed ? "#087253" : restricted ? "#98362D" : Muted;
            var badge = Box(Label(status, 12, foreground, true), background, new(10, 4), 8);
            return LineUp("*,Auto", Label(name, 14), badge);
        }

        var role = Label($"Effective Expo role · {access.Role}", 14, Accent, true);
        var hint = access.Blocked ? "Switch projects or check your token, then refresh." :
            access.State == ProjectState.Offline ? "Reconnect to verify your role and resume budget checks." :
            access.Account == null ? "Refresh to check account permissions again." :
            !access.CanRequestUsage ? "Refresh after your account access changes. Budget checks are paused." :
            "Your token can have fewer permissions than your Expo account.";
        permissionsCard.Child = Box(Stack(false, 11, Label("Expo permissions", 19, Ink, true), role,
            Row("Builds and analytics", access.BuildStatus, access.State == ProjectState.Online, access.Blocked),
            Row("Costs and budgets", access.CostStatus, access.Usage == UsageState.Available,
                access.Blocked || access.Account != null && !access.CanRequestUsage),
            Row("Payment history", access.PaymentStatus, access.CanRequestPayments,
                access.Blocked || access.Account != null && !access.CanRequestPayments),
            Description(hint)), "White", new(20), 12);
    }
    bool ProjectDenied => api is ExpoClient && access.Blocked;

    bool Allowed(Section page) => api is not ExpoClient || page switch
    {
        Section.Costs => access.CanRequestUsage,
        Section.Builds or Section.Releases or Section.Analytics or Section.Favorites => !access.Blocked,
        _ => true
    };

    void ApplyAccess(ProjectAccess next)
    {
        if (api is not ExpoClient || access == next) return;
        bool changed = access.CanRequestUsage != next.CanRequestUsage || access.Blocked != next.Blocked;
        if (access.Account != next.Account || !next.CanRequestUsage)
        {
            CancelCosts();
            CostMessage(next.CanRequestUsage ? "Checking Expo access…" :
                $"Costs · {next.CostStatus}. Budget checks are paused.");
        }
        access = next;
        DrawPermissions();
        if (changed && trigger == paletteButton) HideDetails();
        if (changed && current == Section.Notifications) DrawActivity();
        if (access.Blocked)
        {
            CancelAnalytics();
            cache.Clear();
            StopWatching();
            trackedBuilds.Clear();
            builds.Clear();
            older.Clear();
            starred.Clear();
            hasMore = false;
            offset = 0;
            lastRefresh = null;
            ResetAnalytics();
            ResetFavorites();
            trayQr?.Close();
            popupWindow?.Close();
            if (overlay.IsVisible && pickerLifetime == null) HideDetails();
            if (!Allowed(current)) navigate(Section.Dashboard);
        }
        UpdateNavigation();
        UpdateDiagnostics();
    }
}
