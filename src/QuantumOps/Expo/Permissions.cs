using System.Net;
using System.Text.Json;

namespace QuantumOps;

// The token's effective account permissions can be narrower than its owner's membership.
// Reading the project's builds is independent of account usage and payment access.
sealed record AccountAccess(string Id, string Role, bool CanReadUsage, bool CanReadPayments)
{
    public static AccountAccess? From(string? id, string[]? grants)
    {
        if (string.IsNullOrWhiteSpace(id) || grants == null) return null;
        var role = grants.Contains("OWN") ? "Owner" :
            grants.Contains("ADMIN") ? "Admin" :
            grants.Contains("PUBLISH_PROTECTED") ? "Release Manager" :
            grants.Contains("PUBLISH") ? "Developer" :
            grants.Contains("RUN") ? "Runner" :
            grants.Contains("VIEW") ? "Viewer" :
            grants.Length == 0 ? "No account access" : "Unknown";
        var payments = role is "Owner" or "Admin";
        return new(id, role, payments || grants.Contains("VIEW"), payments);
    }
}

static class ExpoFailure
{
    public static bool Denied(Exception error) => error is UnauthorizedAccessException or
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized };

    public static bool Network(Exception error) => error is OperationCanceledException or
        HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError };

    public static bool Denied(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object) return false;
        static bool HasCode(JsonElement obj, string name) => obj.TryGetProperty(name, out var code)
            && code.ValueKind == JsonValueKind.String && code.GetString() is
                "UNAUTHENTICATED" or "FORBIDDEN" or "UNAUTHORIZED" or "PERMISSION_DENIED" or
                "UNAUTHORIZED_ERROR" or "AUTHENTICATION_ERROR" or "AUTHORIZATION_ERROR" or "EXPERIENCE_NOT_AUTHORIZED";
        return HasCode(error, "code") || error.TryGetProperty("extensions", out var ext)
            && ext.ValueKind == JsonValueKind.Object && (HasCode(ext, "code") || HasCode(ext, "errorCode"));
    }

    public static bool PermissionFieldOnly(JsonElement error) =>
        error.ValueKind == JsonValueKind.Object && error.TryGetProperty("path", out var path) &&
        path.ValueKind == JsonValueKind.Array && path.EnumerateArray().Any(p =>
            p.ValueKind == JsonValueKind.String && p.GetString() == "viewerUserPermission2");
}

enum ProjectState { Pending, Online, Offline, Denied, Unavailable }
enum UsageState { Unchecked, Available, Denied, Unavailable }

sealed record ProjectAccess(ProjectState State, AccountAccess? Account = null,
    UsageState Usage = UsageState.Unchecked, bool PaymentsDenied = false)
{
    public bool Blocked => State == ProjectState.Denied;
    public bool CanRequestUsage => State == ProjectState.Online && Account?.CanReadUsage == true && Usage != UsageState.Denied;
    public bool CanRequestPayments => CanRequestUsage && Account?.CanReadPayments == true && !PaymentsDenied;
    public string Role => State switch
    {
        ProjectState.Offline => "Unverified while offline",
        ProjectState.Denied => "Project access denied",
        ProjectState.Pending => "Checking…",
        _ => Account?.Role ?? "Unavailable"
    };
    public string BuildStatus => State switch
    {
        ProjectState.Online => "Available",
        ProjectState.Denied => "Access denied",
        ProjectState.Offline => "Offline · saved data only",
        ProjectState.Unavailable => "Unavailable",
        _ => "Checking…"
    };
    public string CostStatus => State switch
    {
        ProjectState.Denied => "Access denied",
        ProjectState.Offline => "Offline",
        _ when Account == null => "Unverified",
        _ when !CanRequestUsage => "Access denied",
        _ when Usage == UsageState.Available => "Available",
        _ when Usage == UsageState.Unavailable => "Unavailable · retry",
        _ => "Checked on use"
    };
    public string PaymentStatus => CanRequestPayments ? "Owner or admin access" :
        Account == null ? CostStatus : "Restricted";

    public string Overview => string.Join(Environment.NewLine,
        $"Expo role (effective)   {Role}",
        $"Builds and analytics   {BuildStatus}",
        $"Costs and budgets   {CostStatus}",
        $"Payment history   {PaymentStatus}");
}
