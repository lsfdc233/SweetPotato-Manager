using System.Net;
using SweetPotatoManager.Services;

internal static class ContributorTests
{
    internal static async Task Run(Action<bool, string> check)
    {
        check(MicrosoftAuthService.ResolveClientId(null) == "892d3cdc-c8c6-4840-8f3f-86a1eb9c866e" &&
              MicrosoftAuthService.ResolveClientId(" ") == MicrosoftAuthService.DefaultClientId,
              "Microsoft sign-in has a public client ID on clean machines");
        check(MicrosoftAuthService.ResolveClientId(" custom ") == "custom", "developer Microsoft client override wins");
        const string stats = """
            [{"author":{"id":2,"login":"z"},"total":2,"weeks":[{"a":1,"d":1}]},
             {"author":null,"total":10},
             {"author":{"login":"p/q","id":88},"total":11},
             {"author":{"id":1,"login":"anna"},"total":3,"weeks":[{"a":6,"d":4},{"a":2,"d":7}]},
             {"author":{"id":9,"login":"beta"},"total":2,"weeks":[{"a":0,"d":0}]}]
            """;
        var rows = ContributorService.Parse(stats, true);
        check(rows.Select(x => x.Login).SequenceEqual(["anna","beta","z"]), "rank by commits and break ties by login, skip invalid users");
        check(rows[0].Additions == "+8" && rows[0].Deletions == "−11" && rows[1].Additions == "+0",
            "sum weekly changes and keep actual zero counts");
        check(rows[0].Profile == "https://github.com/anna" && rows[0].Avatar.Host == "avatars.githubusercontent.com",
            "derive contributor links from GitHub identity");
        var calls = 0;
        using var http = new HttpClient(new Handler(url =>
        {
            if (url.Contains("/users/")) return new(HttpStatusCode.OK) { Content = new StringContent("""{"name":"Display"}""") };
            if (url.Contains("/stats/"))
            {
                return ++calls switch
                {
                    1 => new(HttpStatusCode.Accepted),
                    2 => new(HttpStatusCode.OK) { Content = new StringContent(stats) },
                    3 => new(HttpStatusCode.OK) { Content = new StringContent(stats.Replace("\"total\":3","\"total\":1")) },
                    4 => new(HttpStatusCode.NoContent),
                    _ => new(HttpStatusCode.Forbidden)
                };
            }
            return new(HttpStatusCode.OK) { Content = new StringContent("""[{"id":1,"login":"anna","contributions":9}]""") };
        }));
        var service = new ContributorService(http);
        var first = await service.Load(default);
        check(calls == 2 && first[0].Name == "Display", "pending GitHub statistics retried and profile resolved");
        check((await service.Load(default))[0].Login == "beta", "manual refresh recalculates contributor order");
        var fallback = (await service.Load(default)).Single();
        check(fallback.Commits == 9 && fallback.Additions == "—" && fallback.Deletions == "—", "missing GitHub stats never shown as zero");
        try { await service.Load(default); check(false, "rate limit must fail"); }
        catch (HttpRequestException ex) { check(ex.StatusCode == HttpStatusCode.Forbidden, "rate limit surfaced to cached view"); }
        try { await service.Load(default); check(false, "cooldown must block"); }
        catch (HttpRequestException ex)
        {
            check(calls == 5 && ex.StatusCode == HttpStatusCode.TooManyRequests && service.RetryAfter > DateTimeOffset.UtcNow,
                "honor rate limit cooldown without another network request");
        }
        var folder = Directory.CreateTempSubdirectory("spcm-contributors-");
        try
        {
            var file = Path.Combine(folder.FullName, "ranking.json");
            var cache = new ContributorService(http);
            check(cache.Restore(file).Length > 0, "first run has a bundled public ranking");
            ContributorService.Save(file, first);
            check(cache.Restore(file).SequenceEqual(first), "ranking and display names persist across launches");
            File.WriteAllText(file, "broken");
            check(cache.Restore(file).Length > 0, "corrupt local ranking falls back to bundled data");
        }
        finally { folder.Delete(true); }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await service.Load(cancelled.Token); check(false, "cancelled"); }
        catch (OperationCanceledException) { check(true, "navigation cancels ranking requests"); }
    }

    private sealed class Handler(Func<string, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(send(request.RequestUri!.AbsoluteUri));
        }
    }
}
