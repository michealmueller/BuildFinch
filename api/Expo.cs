using System.Text.Json;

namespace QuantumOps.Expo;

static class Queries
{
    const string Fields = "id platform status buildProfile appVersion appBuildVersion createdAt expirationDate artifacts { applicationArchiveUrl }";
    const string Details = Fields + " gitCommitHash gitCommitMessage channel distribution completedAt initiatingActor { displayName } metrics { buildDuration buildQueueTime } error { errorCode }";
    const string ListStart = "query($appId:String!,$offset:Int!,$limit:Int!){app{byId(appId:$appId){id slug ownerAccount{";
    const string ListEnd = "} builds(offset:$offset,limit:$limit){" + Details + "}}}}";
    public const string List = ListStart + "name" + ListEnd;
    public const string ListWithAccess = ListStart + "id name viewerUserPermission2{effectivePermissions}" + ListEnd;
    const string Apps = "appsPaginated(first:50,after:$after){edges{node{id slug}} pageInfo{endCursor hasNextPage}}";
    public const string Projects = "query($after:String){meActor{accounts{name " + Apps + "}}}";
    public const string MoreProjects = "query($accountName:String!,$after:String!){account{byName(accountName:$accountName){name " + Apps + "}}}";
    public const string ById = "query($id:ID!){builds{byId(buildId:$id){project{id slug ... on App {ownerAccount{name}}} " + Details + "}}}";
    public const string Download = "query($id:ID!){builds{byId(buildId:$id){project{id} " + Fields + "}}}";

    public static string PagePrefix(string owner, string slug) =>
        $"https://expo.dev/accounts/{Uri.EscapeDataString(owner)}/projects/{Uri.EscapeDataString(slug)}/builds/";
}

record ExpoResponse(ExpoData? Data, JsonElement[]? Errors);
record ExpoData(Lookup<Project>? App, Lookup<Build>? Builds, ActorAccounts? MeActor = null, AccountLookup? Account = null);
record ActorAccounts(Account[]? Accounts);
record AccountLookup(Account? ByName);
record Account(string Name, AppConnection? AppsPaginated);
record AppConnection(AppEdge[] Edges, PageInfo PageInfo);
record AppEdge(AppIdentity Node);
record AppIdentity(string Id, string Slug);
record PageInfo(string? EndCursor, bool HasNextPage);
record Lookup<T>(T? ById);
record Project(string Slug, Owner OwnerAccount, Build[]? Builds, string? Id = null);
record Owner(string Name, string? Id = null, ViewerAccess? ViewerUserPermission2 = null);
record ViewerAccess(string[]? EffectivePermissions);
record Archive(Uri? ApplicationArchiveUrl);
record ProjectRef(string Id, string? Slug = null, Owner? OwnerAccount = null);
record Actor(string? DisplayName);
record BuildMetrics(int? BuildDuration, int? BuildQueueTime);
record BuildError(string? ErrorCode);
record Build(string Id, string Platform, string Status, string? BuildProfile,
    string? AppVersion, string? AppBuildVersion, string CreatedAt, DateTimeOffset? ExpirationDate = null,
    Archive? Artifacts = null, ProjectRef? Project = null, string? GitCommitHash = null,
    string? GitCommitMessage = null, string? Channel = null, string? Distribution = null,
    DateTimeOffset? CompletedAt = null, Actor? InitiatingActor = null, BuildMetrics? Metrics = null, BuildError? Error = null)
{
    public bool Expired => ExpirationDate <= DateTimeOffset.UtcNow;
    public string? FileType => Status == "FINISHED" && !Expired &&
        Artifacts?.ApplicationArchiveUrl is { Scheme: "https", Host: "expo.dev", IsDefaultPort: true, UserInfo.Length: 0, Fragment.Length: 0 } url
        ? Path.GetExtension(url.AbsolutePath) switch
        {
            ".apk" => "apk", ".aab" => "aab", ".ipa" => "ipa",
            ".gz" when url.AbsolutePath.EndsWith(".tar.gz") => "tar.gz", ".zip" => "zip", _ => null
        } : null;
    public object Summary(string? prefix) => new
    {
        Id, Platform, Status, BuildProfile, AppVersion, AppBuildVersion, CreatedAt,
        Expired, FileType, PageUrl = prefix is null ? null : prefix + Id,
        GitCommitHash, GitCommitMessage, Channel, Distribution, CompletedAt, ExpirationDate,
        InitiatedBy = InitiatingActor?.DisplayName
    };
}
