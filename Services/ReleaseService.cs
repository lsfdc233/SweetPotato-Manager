// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Security.Cryptography;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace SweetPotatoManager.Services;

// The hosts discover releases. Only a signed index can authorize a package.
internal sealed class ReleaseService : Velopack.Sources.IUpdateSource
{
    internal const string Key = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAqBlqsCWkg6eLZeU/KEI4l5jAdj66uGOC3CQqKy3NOqpak+r96vEW+81zR4F5dwufRlBwWvRGrPVb1ZdYfNKKMOcMpo2XuzlYWVtSqXuFrwGAeyLfR02pKw5vZfyvQXaLLSBnU0KX5lOWV27C2Kx4Ix9vMPce0SrSfhxZaE+LZ1zVGJibf8Qkqzao72GhWOwa2HhoQStFmeRffUY/AQo3tT03ISycVNbMUQMG/bo80Ny/xBPecuEs4XSAVPMosf7UHKXHDvHMVl0/YZ9iSYweVimegh+F5u5FJkTCaZ95mWmB58rfXAtqQex6V1tAa6b1G0Z5fSLOD/+UaOD8NG0jaxcxnFjE08tASUUcBj4Q3AelTIe64SjtiOU4hXK34MqEUQ5lMt1CCFnd69F/FZJpxhBOdF7U+bkFQtmJBFYNVPprlG14tyITcXqnm6D+r9trqjZjXAjSzVax/F/qEnTc6DOcTOSuQZ3a4wdeNK66qDkSkz1HPAa9f91c6LbGdUVZAgMBAAE=";
    internal const string Id = "SPCM";
    internal const string Index = "releases.win-x64.json";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(12) };
    static ReleaseService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("SPCM/" + AppInfo.Version);
    private HttpClient _client = Http;
    private readonly string[] _roots;
    private readonly VelopackAssetFeed _feed;
    public VelopackAsset Latest { get; }
    public string Tag { get; }
    internal DateTimeOffset? BuiltAt { get; private set; }
    internal DateTimeOffset? PublishedAt { get; private set; }
    internal string? ReleaseBody { get; private set; }
    internal string Site => AppInfo.ManagerMainRepo;
    internal string ReleaseUrl => $"{Site}/releases/tag/{Tag}";
    internal string FullUrl => $"{Site}/releases/download/{Tag}/{Latest.FileName}";
    public string? DeltaBase { get; private set; }
    private Dictionary<string, string>? _inventory;
    private ReleaseService(string tag, string[] roots, VelopackAssetFeed feed)
    {
        Tag = tag;
        _roots = roots;
        _feed = feed;
        Latest = feed.Assets.Single(a => a.Type == VelopackAssetType.Full);
    }

    internal static ReleaseService Validate(byte[] bytes, byte[] signature, string tag, bool preview,
        string[] roots, string publicKey)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        if (!rsa.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("版本索引签名无效");
        using var json = JsonDocument.Parse(bytes);
        if (json.RootElement.GetProperty("SpcmTag").GetString() != tag ||
            !Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+-\d{5}(-preview\.\d+)?\z"))
            throw new InvalidDataException("版本标识不匹配");
        var feed = VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(bytes));
        var source = new ReleaseService(tag, roots, feed);
        if (json.RootElement.TryGetProperty("SpcmBuiltAt", out var built) &&
            built.ValueKind == JsonValueKind.String && built.TryGetDateTimeOffset(out var builtAt))
            source.BuiltAt = builtAt;
        if (json.RootElement.TryGetProperty("SpcmFiles", out var files))
            source._inventory = files.Deserialize<Dictionary<string, string>>();
        if (json.RootElement.TryGetProperty("SpcmBase", out var previous))
            source.DeltaBase = previous.GetString();
        var version = source.Latest.Version;
        // 与 build-installer.ps1 一致，第三段使用递增的五位构建号，去掉前导零。
        var match = Regex.Match(tag, @"^v(\d+\.\d+)\.\d+-(\d{5})(-preview\.\d+)?\z");
        var expected = $"{match.Groups[1].Value}.{int.Parse(match.Groups[2].Value)}{match.Groups[3].Value}";
        if (version.IsPrerelease && !preview || version.ToString() != expected)
            throw new InvalidDataException("更新通道或版本不匹配");
        foreach (var a in feed.Assets)
            if (a.PackageId != Id || a.Version != version || !Regex.IsMatch(a.FileName, @"^SPCM-[A-Za-z0-9.-]+\.nupkg\z")
                || a.Size <= 0 || !Regex.IsMatch(a.SHA256, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("更新包元数据无效");
        return source;
    }

    private static async Task<byte[]> Small(HttpClient client, string url, CancellationToken ct)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    internal static Task<ReleaseService> Discover(bool preview, CancellationToken token) =>
        Discover(preview, token, Http, Key);

    internal static async Task<ReleaseService> Discover(bool preview, CancellationToken token,
        HttpClient client, string publicKey)
    {
        using var race = CancellationTokenSource.CreateLinkedTokenSource(token);
        race.CancelAfter(TimeSpan.FromSeconds(25));
        var ct = race.Token;
        string? directTag = null;
        async Task<ReleaseService?> Read(string prefix)
        {
            try
            {
                var api = prefix + AppInfo.ManagerMainReleaseApi;
                using var list = JsonDocument.Parse(await Small(client, preview ? api.Replace("/latest", "") : api, ct));
                var releases = preview ? list.RootElement.EnumerateArray().ToArray() : new[] { list.RootElement };
                var choices = new List<ReleaseService>();
                foreach (var release in releases.Where(r => !r.GetProperty("draft").GetBoolean())
                    .Where(r => r.GetProperty("assets").EnumerateArray().Any(a => a.GetProperty("name").GetString() == Index))
                    .GroupBy(r => r.GetProperty("prerelease").GetBoolean()).Select(g => g.First()))
                {
                    var tag = release.GetProperty("tag_name").GetString()!;
                    if (!Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+-\d{5}(-preview\.\d+)?\z")) continue;
                    if (prefix.Length == 0 && !preview) Volatile.Write(ref directTag, tag);
                    var direct = $"{AppInfo.ManagerMainRepo}/releases/download/{tag}/";
                    var index = prefix + direct + Index;
                    var pair = await Task.WhenAll(Small(client, index, ct), Small(client, index + ".sig", ct));
                    // 每条线路独立读取并验签。两条下载路径都固定到同一个已验证的版本。
                    var verified = Validate(pair[0], pair[1], tag, preview,
                        [direct, AppInfo.GhProxyPrefix + direct], publicKey);
                    verified._client = client;
                    if (release.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String)
                        verified.ReleaseBody = body.GetString();
                    if (release.TryGetProperty("published_at", out var date) &&
                        date.ValueKind == JsonValueKind.String && date.TryGetDateTimeOffset(out var published))
                        verified.PublishedAt = published;
                    choices.Add(verified);
                }
                return choices.MaxBy(x => x.Latest.Version);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 一条线路的网络、格式或签名错误不能终止另一条线路。
                System.Diagnostics.Debug.WriteLine($"Manager release ({prefix}GitHub): {ex.Message}");
                return null;
            }
        }

        try
        {
            var direct = Read("");
            var proxy = Read(AppInfo.GhProxyPrefix);
            var first = await Task.WhenAny(direct, proxy).WaitAsync(token);
            var other = first == direct ? proxy : direct;
            var best = await first;
            if (best == null)
                best = await other.WaitAsync(token);
            else
            {
                // 代理可能缓存旧版。短暂等待原站追上，但不让失联原站拖满整个超时。
                if (first == proxy && !direct.IsCompleted)
                {
                    await Task.WhenAny(direct, Task.Delay(TimeSpan.FromSeconds(1), token));
                    // 若原站已报告不同标签，再给它一点时间验签。未签名的标签不能决定版本。
                    if (!direct.IsCompleted && Volatile.Read(ref directTag) is { } tag && tag != best.Tag)
                        await Task.WhenAny(direct, Task.Delay(TimeSpan.FromSeconds(4), token));
                }
                if (other.IsCompletedSuccessfully && await other is { } candidate &&
                    candidate.Latest.Version > best.Latest.Version)
                    best = candidate;
            }
            token.ThrowIfCancellationRequested();
            return best ?? throw new IOException("GitHub 和 gh-proxy 均未返回有效的已签名版本索引。");
        }
        finally { await race.CancelAsync(); }
    }

    public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string? channel,
        Guid? stagingId, VelopackAsset? latestLocalRelease) => Task.FromResult(_feed);

    internal static async Task Verify(string path, VelopackAsset asset, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        if (file.Length != asset.Size || !Convert.ToHexString(await SHA256.HashDataAsync(file, ct))
            .Equals(asset.SHA256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新包 SHA-256 校验失败");
    }

    // A delta reconstruction has different ZIP metadata. Accept only the exact signed file set.
    internal async Task VerifyStaged(string path, CancellationToken ct)
    {
        try { await Verify(path, Latest, ct); return; }
        catch (InvalidDataException) when (_inventory is { Count: > 0 }) { }
        var remaining = new Dictionary<string, string>(_inventory, StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0 && entry.Length == 0) continue;
            if (!remaining.Remove(entry.FullName.Replace('\\', '/'), out var expected))
                throw new InvalidDataException("重建包文件列表不匹配");
            await using var stream = entry.Open();
            if (Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)) != expected)
                throw new InvalidDataException("重建包文件校验失败");
        }
        if (remaining.Count != 0) throw new InvalidDataException("重建包存在缺失文件");
    }

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset asset, string localFile,
        Action<int> progress, CancellationToken cancelToken)
    {
        if (_roots.Length != 2) throw new InvalidOperationException("缺少管理器更新线路");
        using var direct = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        using var proxy = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        var timeouts = new[] { direct, proxy };
        int winner = -1, last = -1;
        void Report(int percent)
        {
            if (percent > last) progress(last = percent);
        }

        // 竞速只读开头，不为每条线路各下载一整份。只有选中的流能写暂存文件。
        async Task<Exception?> Race(int lane)
        {
            try
            {
                await Fetch(_roots[lane], asset, localFile, Report, timeouts[lane], () =>
                {
                    if (Interlocked.CompareExchange(ref winner, lane, -1) != -1) return false;
                    timeouts[1 - lane].Cancel();
                    return true;
                });
                return null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return ex; }
        }

        var results = await Task.WhenAll(Race(0), Race(1));
        cancelToken.ThrowIfCancellationRequested();
        if (winner < 0) throw new IOException("GitHub 和 gh-proxy 均无法下载更新包。", results[0] ?? results[1]);
        if (results[winner] == null) return;

        // 已选中的连接也可能断流或返回损坏的内容。重新从另一条线路完整获取一次。
        using var retry = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        try { await Fetch(_roots[1 - winner], asset, localFile, Report, retry, () => true); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            cancelToken.ThrowIfCancellationRequested();
            throw new IOException("两条线路均未能下载并校验更新包。", ex);
        }
    }

    private async Task Fetch(string root, VelopackAsset asset, string destination, Action<int> report,
        CancellationTokenSource timeout, Func<bool> select)
    {
        var ct = timeout.Token;
        var idle = TimeSpan.FromSeconds(30);
        timeout.CancelAfter(idle);
        using var response = await _client.GetAsync(root + asset.FileName, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != asset.Size)
            throw new InvalidDataException("更新包大小与签名索引不符");
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[(int)Math.Min(512 * 1024, asset.Size)];
        // 超时限制等待下一批数据的时间，避免慢速但持续传输的连接被误判。
        for (int offset = 0; offset < buffer.Length;)
        {
            timeout.CancelAfter(idle);
            int received = await input.ReadAsync(buffer.AsMemory(offset), ct);
            if (received == 0) throw new EndOfStreamException("更新包提前结束");
            offset += received;
        }
        ct.ThrowIfCancellationRequested();
        if (!select()) return;

        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                int count = buffer.Length;
                do
                {
                    if (output.Position + count > asset.Size) throw new InvalidDataException("超出更新包声明大小");
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                    report((int)Math.Min(99, output.Position * 100 / asset.Size));
                    timeout.CancelAfter(idle);
                    count = await input.ReadAsync(buffer, ct);
                } while (count > 0);
            }
            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            await Verify(temp, asset, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: true);
            report(100);
        }
        finally { File.Delete(temp); }
    }
}
