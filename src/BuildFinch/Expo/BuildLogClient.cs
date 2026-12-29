using System.Text;

namespace BuildFinch;

interface IBuildLogSource
{
    Task<BuildLog> Logs(string path, string id, CancellationToken ct);
}

sealed partial class ExpoClient : IBuildLogSource
{
    sealed record LogData(Expo.Lookup<LogBuild>? Builds);
    sealed record LogBuild(string Id, Expo.ProjectRef Project, string[]? LogFiles);
    const string LogQuery = "query($id:ID!){builds{byId(buildId:$id){id project{id} logFiles}}}";

    public async Task<BuildLog> Logs(string path, string id, CancellationToken ct)
    {
        var project = ProjectFor(path);
        if (!Guid.TryParseExact(id, "D", out _) || project != ActiveId) throw new UnauthorizedAccessException();
        var data = await QueryData<LogData>(token!, LogQuery, new { id }, ct);
        var row = data.Builds?.ById;
        if (row?.Id != id || row.Project?.Id != project || project != ActiveId)
            throw new UnauthorizedAccessException();
        if (row.LogFiles is not { Length: > 0 }) return new([], false);
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All
        });
        return await ReadLogs(http, row.LogFiles, ct).ConfigureAwait(false);
    }

    internal static async Task<BuildLog> ReadLogs(HttpClient http, string[] sources, CancellationToken ct)
    {
        var lines = new Queue<string>();
        var left = 8 * 1024 * 1024;
        var partial = sources.Length > 8;
        foreach (var source in sources.TakeLast(8))
        {
            if (!Uri.TryCreate(source, UriKind.Absolute, out var url) ||
                url is not { Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0, Fragment.Length: 0 } ||
                !(url.Host is "expo.dev" or "storage.googleapis.com" or "expo.io" ||
                  url.Host.EndsWith(".expo.dev", StringComparison.Ordinal) ||
                  url.Host.EndsWith(".storage.googleapis.com", StringComparison.Ordinal)))
            {
                partial = true;
                continue;
            }
            using var reply = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!reply.IsSuccessStatusCode) { partial = true; continue; }
            await using var input = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[left + 1];
            var count = await input.ReadAtLeastAsync(buffer, buffer.Length, false, ct).ConfigureAwait(false);
            if (count > left)
            {
                // Never export an incomplete line from a truncated response.
                count = Array.LastIndexOf(buffer, (byte)'\n', left - 1, left) + 1;
                left = count;
                partial = true;
            }
            left -= count;
            using var reader = new StringReader(Encoding.UTF8.GetString(buffer, 0, count));
            var inKey = false;
            while (reader.ReadLine() is { } line)
            {
                ct.ThrowIfCancellationRequested();
                if (line.Contains("-----BEGIN", StringComparison.OrdinalIgnoreCase)) inKey = true;
                if (inKey)
                {
                    if (line.Contains("-----END", StringComparison.OrdinalIgnoreCase)) inKey = false;
                    partial = true;
                    continue;
                }
                if (line.Length > 8192) { partial = true; continue; }
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (lines.Count == 20000) { lines.Dequeue(); partial = true; }
                lines.Enqueue(line);
            }
            if (left == 0) { partial = true; break; }
        }
        return new(lines.Select(LogLine.Parse).ToArray(), partial);
    }
}
