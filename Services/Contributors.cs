using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services;

internal sealed record Contributor(string Login, long Id, int Commits, long? Added, long? Removed)
{
    public string Name { get; init; } = Login;
    public string Profile => "https://github.com/" + Uri.EscapeDataString(Login);
    public Uri Avatar => new($"https://avatars.githubusercontent.com/u/{Id}?s=192");
    public string Additions => Added is long n ? $"+{n}" : "—";
    public string Deletions => Removed is long n ? $"−{n}" : "—";
    public string Summary => $"{Name} (@{Login}) · {Commits} 次提交" +
        (Added.HasValue ? $" · 新增 {Added} 行，删除 {Removed} 行" : " · 行数暂不可用");
}

internal sealed class ContributorService(HttpClient client)
{
    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    public static ContributorService GitHub { get; } = new(Http);
    private readonly Dictionary<long, string> _names = new();

    private async Task<HttpResponseMessage> Get(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("SPCM/" + AppInfo.Version);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        return await client.SendAsync(request, token).ConfigureAwait(false);
    }

    public async Task<Contributor[]> Load(CancellationToken token)
    {
        Contributor[]? rows = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var response = await Get(AppInfo.ManagerMainApi + "/stats/contributors?per_page=100", token);
            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                if (attempt < 2) await Task.Delay(TimeSpan.FromSeconds(1 + attempt), token);
                continue;
            }
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.UnprocessableEntity) break;
            response.EnsureSuccessStatusCode();
            rows = Parse(await response.Content.ReadAsStringAsync(token), true);
            break;
        }
        if (rows is not { Length: > 0 })
        {
            using var list = await Get(AppInfo.ManagerMainApi + "/contributors?per_page=100", token);
            list.EnsureSuccessStatusCode();
            rows = Parse(await list.Content.ReadAsStringAsync(token), false);
        }

        // Keep profile lookups out of the refresh path once cached. Anonymous API requests are limited.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        async Task<string> DisplayName(Contributor item)
        {
            try
            {
                using var profile = await Get("https://api.github.com/users/" + Uri.EscapeDataString(item.Login), timeout.Token);
                if (profile.IsSuccessStatusCode)
                {
                    using var data = JsonDocument.Parse(await profile.Content.ReadAsStringAsync(timeout.Token));
                    if (data.RootElement.TryGetProperty("name", out var value) && value.GetString()?.Trim() is { Length: > 0 } name)
                        return name;
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException) { }
            return item.Login;
        }

        var missing = rows.Take(10).Where(c => !_names.ContainsKey(c.Id)).ToArray();
        var names = await Task.WhenAll(missing.Select(DisplayName));
        token.ThrowIfCancellationRequested();
        for (int i = 0; i < missing.Length; i++) _names[missing[i].Id] = names[i];
        return rows.Select(c => c with { Name = _names.GetValueOrDefault(c.Id, c.Login) }).ToArray();
    }

    internal static Contributor[] Parse(string json, bool statistics)
    {
        using var doc = JsonDocument.Parse(json);
        var results = new List<Contributor>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            var user = statistics ? row.GetProperty("author") : row;
            if (user.ValueKind != JsonValueKind.Object || !user.TryGetProperty("login", out var key) ||
                key.GetString() is not { } login || !Regex.IsMatch(login, @"\A[a-zA-Z0-9-]{1,39}(\[bot\])?\z") ||
                !user.TryGetProperty("id", out var id) || !id.TryGetInt64(out var number) || number <= 0) continue;
            var count = row.GetProperty(statistics ? "total" : "contributions").GetInt32();
            long? added = null, removed = null;
            if (statistics && row.TryGetProperty("weeks", out var weeks) && weeks.ValueKind == JsonValueKind.Array && weeks.GetArrayLength() > 0)
            {
                added = weeks.EnumerateArray().Sum(w => w.GetProperty("a").GetInt64());
                removed = weeks.EnumerateArray().Sum(w => w.GetProperty("d").GetInt64());
            }
            results.Add(new(login, number, count, added, removed));
        }
        return results.OrderByDescending(x => x.Commits).ThenBy(x => x.Login, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(x => x.Id).ToArray();
    }
}
