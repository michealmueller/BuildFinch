using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace BuildFinch;

record ExpoProject(string Id, string Slug, string? Owner)
{
    internal static readonly ExpoProject Unselected = new("", "Choose an Expo project", null);
    internal string Label => string.IsNullOrWhiteSpace(Owner) ? Slug : $"@{Owner}/{Slug}";
}

sealed partial class ExpoClient : BuildsClient
{
    readonly HttpClient graph;
    readonly HttpClient files;
    string? token;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> verifiedProjects = new();
    internal string ActiveId { get; private set; } = "";
    internal static string Key(string id) => $"projects/{Guid.ParseExact(id, "D"):D}/builds";

    public ExpoClient() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false },
        new HttpClientHandler { UseCookies = false }) { }

    internal ExpoClient(HttpMessageHandler metadata, HttpMessageHandler archives)
    {
        graph = new(metadata) { Timeout = TimeSpan.FromSeconds(25) };
        files = new(archives) { Timeout = TimeSpan.FromSeconds(45) };
    }

    static string ValidateToken(string value)
    {
        value = value.Trim();
        if (value.Length is 0 or > 1024 || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '=' or '+' or '/')))
            throw new ArgumentException("Invalid Expo token format.");
        return value;
    }

    public async Task<Page> Connect(string value, CancellationToken ct, string id)
    {
        value = ValidateToken(value);
        id = Guid.ParseExact(id, "D").ToString("D");
        var first = await FetchPage(value, id, 0, ct);
        ct.ThrowIfCancellationRequested();
        verifiedProjects.Clear();
        token = value;
        Activate(id);
        return first;
    }

    // For transport failures during saved-token startup only. Refresh will retry Expo.
    internal void RetryWithSavedCredential(string value, string id)
    {
        token = ValidateToken(value);
        Activate(id);
    }

    void Activate(string id)
    {
        ActiveId = id;
        verifiedProjects[Key(id)] = id;
    }

    internal async Task<Page> Switch(string id, CancellationToken ct)
    {
        id = Guid.ParseExact(id, "D").ToString("D");
        var page = await FetchPage(token ?? throw new UnauthorizedAccessException(), id, 0, ct);
        ct.ThrowIfCancellationRequested();
        Activate(id);
        return page;
    }

    internal async Task<ExpoProject[]> Discover(CancellationToken ct, string? credential = null)
    {
        var auth = credential == null ? token ?? throw new UnauthorizedAccessException() : ValidateToken(credential);
        var result = await Query(auth, Expo.Queries.Projects, new { after = (string?)null }, ct);
        if (result.MeActor?.Accounts is not { } accounts) throw new InvalidDataException();
        var projects = new Dictionary<Guid, ExpoProject>();
        foreach (var account in accounts)
        {
            if (string.IsNullOrWhiteSpace(account?.Name)) continue;
            var page = account.AppsPaginated;
            var cursors = new HashSet<string>();
            while (page is { Edges: not null, PageInfo: not null })
            {
                foreach (var edge in page.Edges)
                    if (edge?.Node is { Slug.Length: > 0 } app && Guid.TryParseExact(app.Id, "D", out var guid))
                        projects.TryAdd(guid, new(guid.ToString("D"), app.Slug, account.Name));
                if (!page.PageInfo.HasNextPage) break;
                var after = page.PageInfo.EndCursor;
                if (string.IsNullOrEmpty(after) || !cursors.Add(after)) throw new InvalidDataException();
                var more = await Query(auth, Expo.Queries.MoreProjects, new { accountName = account.Name, after }, ct);
                if (more.Account?.ByName is not { } next || next.Name != account.Name) throw new InvalidDataException();
                page = next.AppsPaginated;
            }
        }
        return projects.Values.OrderBy(p => p.Owner).ThenBy(p => p.Slug).ToArray();
    }

    Task<Expo.ExpoData> Query(string credential, string query, object variables, CancellationToken ct) =>
        QueryData<Expo.ExpoData>(credential, query, variables, ct);

    sealed class PermissionFieldUnavailable : Exception { }

    sealed record GraphResult<T>(T? Data, JsonElement[]? Errors);

    async Task<T> QueryData<T>(string credential, string query, object variables, CancellationToken ct) where T : class
    {
        // Authorization is scoped to this exact endpoint. Never attach it to an archive request.
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.expo.dev/graphql")
        {
            Content = JsonContent.Create(new { query, variables })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        using var response = await graph.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<GraphResult<T>>(ct).ConfigureAwait(false);
        if (result?.Errors is { Length: > 0 } errors)
        {
            if (query == Expo.Queries.ListWithAccess && errors.All(ExpoFailure.PermissionFieldOnly))
                throw new PermissionFieldUnavailable();
            if (errors.Any(ExpoFailure.Denied)) throw new UnauthorizedAccessException("Expo access denied.");
            throw new InvalidDataException("Expo query failed.");
        }
        if (result?.Data == null)
            throw new InvalidDataException("Expo query failed.");
        return result.Data;
    }

    // A queued download retains its original key even when the UI switches projects.
    string ProjectFor(string path) => verifiedProjects.TryGetValue(path, out var id) && token != null
        ? id : throw new UnauthorizedAccessException();
    public override Task<string> ProjectPath(CancellationToken ct) => token == null
        ? Task.FromException<string>(new UnauthorizedAccessException()) : Task.FromResult(Key(ActiveId));

    public override Task<Page> List(string path, int offset, CancellationToken ct) =>
        FetchPage(token!, ProjectFor(path), offset, ct);

    async Task<Page> FetchPage(string credential, string id, int offset, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var variables = new { appId = id, offset, limit = 20 };
        Expo.ExpoData data;
        var withAccess = offset == 0;
        try
        {
            data = await Query(credential, withAccess ? Expo.Queries.ListWithAccess : Expo.Queries.List, variables, ct)
                .ConfigureAwait(false);
        }
        catch (PermissionFieldUnavailable)
        {
            // An account field can be restricted even when the project itself is readable.
            withAccess = false;
            data = await Query(credential, Expo.Queries.List, variables, ct).ConfigureAwait(false);
        }
        if (data.App?.ById is not { Builds: { } rows, OwnerAccount.Name.Length: > 0, Slug.Length: > 0 } project || project.Id != id)
            throw new InvalidDataException("Project unavailable.");
        var prefix = Expo.Queries.PagePrefix(project.OwnerAccount.Name, project.Slug);
        return new Page("expo", project.Slug, rows.Select(row => Summary(row, prefix, project.Slug)).ToArray(), project.OwnerAccount.Name)
        {
            Access = withAccess ? AccountAccess.From(project.OwnerAccount.Id,
                project.OwnerAccount.ViewerUserPermission2?.EffectivePermissions) : null
        };
    }

    static Build Summary(Expo.Build row, string prefix, string slug)
    {
        if (!Guid.TryParseExact(row.Id, "D", out _) || string.IsNullOrEmpty(row.Platform) || string.IsNullOrEmpty(row.Status)
            || !DateTimeOffset.TryParse(row.CreatedAt, out var created)) throw new InvalidDataException();
        return new(row.Id, row.Platform, row.Status, row.BuildProfile, row.AppVersion, row.AppBuildVersion, created,
            row.Expired, row.FileType, prefix + row.Id, row.GitCommitHash, row.GitCommitMessage, row.Channel,
            row.Distribution, row.CompletedAt, row.ExpirationDate, row.InitiatingActor?.DisplayName)
        {
            ProjectSlug = slug,
            BuildDurationMs = row.Metrics?.BuildDuration,
            QueueDurationMs = row.Metrics?.BuildQueueTime,
            ErrorCode = row.Error?.ErrorCode
        };
    }

    async Task<Expo.Build?> Resolve(string path, string id, string query, CancellationToken ct)
    {
        if (!Guid.TryParseExact(id, "D", out _)) return null;
        var projectId = ProjectFor(path);
        return await ResolveProjectBuild(projectId, id, query, ct).ConfigureAwait(false);
    }

    async Task<Expo.Build?> ResolveProjectBuild(string projectId, string id, string query, CancellationToken ct)
    {
        var credential = token ?? throw new UnauthorizedAccessException();
        var row = (await Query(credential, query, new { id }, ct).ConfigureAwait(false)).Builds?.ById;
        return row?.Project?.Id == projectId && row.Id == id ? row : null;
    }

    public override async Task<Build?> Favorite(string path, string id, CancellationToken ct)
    {
        try
        {
            var row = await Resolve(path, id, Expo.Queries.ById, ct);
            return row?.Project is { Slug.Length: > 0, OwnerAccount.Name.Length: > 0 } project
                ? Summary(row, Expo.Queries.PagePrefix(project.OwnerAccount.Name, project.Slug), project.Slug) : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidDataException or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    protected override async Task<HttpResponseMessage> OpenArchive(string path, Build build, CancellationToken ct)
    {
        var row = await Resolve(path, build.Id, Expo.Queries.Download, ct).ConfigureAwait(false);
        if (row?.FileType is not { } type || type != build.FileType)
            throw new HttpRequestException("Archive unavailable.", null, HttpStatusCode.Gone);
        return await files.GetAsync(row.Artifacts!.ApplicationArchiveUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
    }

    public override void Dispose()
    {
        token = null;
        graph.Dispose();
        files.Dispose();
    }
}
