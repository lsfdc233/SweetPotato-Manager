// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Updates;

/// <summary>缺图时再按 Modrinth 文件指纹查找。未下载的公开更新项只能按项目标识查询。</summary>
internal sealed class ProjectIcons(HttpClient http, string cache)
{
    private const string Api = "https://api.modrinth.com/v2/";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(8) };
    internal static readonly Lazy<ProjectIcons> Shared = new(() =>
        new(Client, Path.Combine(AppEnvironment.DataRoot, "cache", "project-icons")));
    private readonly SemaphoreSlim _network = new(2);
    private readonly Dictionary<string, DateTime> _misses = [];

    internal static string? ProjectSlug(IconRequest request)
    {
        if (request.Project is { Length: > 1 } project && Regex.IsMatch(project, @"\A[A-Za-z0-9_-]{2,64}\z"))
            return project;
        // 不提交本地目录名。仅对未下载的更新，从仓库里的公开文件名推导项目短名。
        var stem = Path.GetFileNameWithoutExtension(request.EnabledName);
        stem = Regex.Replace(stem, @"^(?:(?:\[[^\]]+\]|【[^】]+】)\s*)+", "");
        stem = Regex.Replace(stem, @"(?i)[-_ +](?:(?:mc|v|r)?\d+\.\d|forge\b|neoforge\b|fabric\b).*", "");
        stem = Regex.Replace(stem, @"(?i)[-_ ](neoforge|fabric|forge)$", "").Replace(' ', '-').ToLowerInvariant();
        return Regex.IsMatch(stem, @"\A[a-z0-9][a-z0-9_-]{1,63}\z") ? stem : null;
    }

    internal async Task<byte[]?> GetAsync(IconRequest request, CancellationToken ct)
    {
        if (request.Kind == null) return null;
        await _network.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(14));
            return await Fetch(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or ArgumentException or OperationCanceledException or InvalidDataException)
        { return null; }
        finally { _network.Release(); }
    }

    private async Task<byte[]?> Fetch(IconRequest request, CancellationToken ct)
    {
        string? project = null;
        string key;
        FileInfo? file = null;
        if (request.LocalPath is { } path && File.Exists(path))
        {
            file = new FileInfo(path);
            if (file.Length is <= 0 or > 268435456 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        }
        else
        {
            if (Directory.Exists(request.LocalPath) || (project = ProjectSlug(request)) == null) return null;
            key = project;
        }
        key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(request.Kind + "|" + key)));
        var target = new FileInfo(Path.Combine(cache, key + ".img"));
        if (target.Exists && target.Length is > 0 and <= FileIcons.MaxBytes && !target.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && target.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-14))
            return await File.ReadAllBytesAsync(target.FullName, ct).ConfigureAwait(false);
        lock (_misses)
        {
            if (_misses.TryGetValue(key, out var retry) && retry > DateTime.UtcNow) return null;
            if (_misses.Count >= 1024) _misses.Clear();
            _misses[key] = DateTime.UtcNow.AddMinutes(5);
        }

        try
        {
            if (file != null)
            {
                string hash;
                await using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    hash = Convert.ToHexStringLower(await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false));
                var version = await Json(Api + "version_file/" + hash + "?algorithm=sha1", ct).ConfigureAwait(false);
                if (!version.TryGetProperty("project_id", out var id)) return null;
                project = id.GetString();
            }
            if (project == null || !Regex.IsMatch(project, @"\A[A-Za-z0-9_-]{2,64}\z")) return null;
            var meta = await Json(Api + "project/" + project, ct).ConfigureAwait(false);
            if (!meta.TryGetProperty("project_type", out var type) || type.GetString() != request.Kind ||
                !meta.TryGetProperty("icon_url", out var icon) ||
                !Uri.TryCreate(icon.GetString(), UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Host != "cdn.modrinth.com") return null;
            var bytes = await Get(uri, FileIcons.MaxBytes, ct).ConfigureAwait(false);
            if (bytes.Length == 0) return null;
            try
            {
                Directory.CreateDirectory(cache);
                var tmp = target.FullName + "." + Guid.NewGuid().ToString("N");
                try
                {
                    await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                    File.Move(tmp, target.FullName, true);
                }
                finally { File.Delete(tmp); }
                lock (_misses) _misses.Remove(key);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return bytes;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_misses) _misses.Remove(key);
            throw;
        }
    }

    private async Task<JsonElement> Json(string url, CancellationToken ct) =>
        JsonSerializer.Deserialize<JsonElement>(await Get(new Uri(url), 1024 * 1024, ct).ConfigureAwait(false));

    private async Task<byte[]> Get(Uri uri, int limit, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("SweetPotatoClient-Manager/" + AppInfo.Version + " (https://github.com/lsfdc233/SweetPotatoClient-Manager)");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException();
        using var output = new MemoryStream();
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[16384];
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException();
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
