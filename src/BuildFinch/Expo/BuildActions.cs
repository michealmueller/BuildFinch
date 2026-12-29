namespace BuildFinch;

sealed partial class ExpoClient
{
    sealed record ActionData(ActionResult? Build);
    sealed record ActionResult(ActionBuild? Result);
    sealed record ActionBuild(string Id, Expo.ProjectRef Project);

    internal static string? Operation(string platform, string status) => status switch
    {
        "NEW" or "IN_QUEUE" or "IN_PROGRESS" => "cancelBuild",
        "ERRORED" when platform == "ANDROID" => "retryAndroidBuild",
        "ERRORED" when platform == "IOS" => "retryIosBuild",
        _ => null
    };

    internal async Task<string> ChangeBuild(string path, Build build, CancellationToken ct)
    {
        var project = ProjectFor(path);
        var operation = Operation(build.Platform, build.Status);
        if (operation == null || ActiveId != project) throw new InvalidOperationException();
        var row = await Resolve(path, build.Id, Expo.Queries.ById, ct);
        if (row == null || row.Platform != build.Platform || Operation(row.Platform, row.Status) != operation ||
            ActiveId != project) throw new InvalidOperationException();
        ct.ThrowIfCancellationRequested();
        var query = "mutation($id:ID!){build{result:" + operation + "(buildId:$id){id project{id}}}}";
        var data = await QueryData<ActionData>(token!, query, new { id = build.Id }, ct);
        var result = data.Build?.Result;
        if (result?.Project?.Id != project || !Guid.TryParseExact(result.Id, "D", out _) ||
            operation == "cancelBuild" && result.Id != build.Id) throw new InvalidDataException();
        return result.Id;
    }
}
