// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Diagnostics;

// 下载地址由可信源和 Maven 路径重建，不跟随版本 JSON 中的任意地址或重定向。
internal sealed partial class LibraryRepair
{
    private static readonly HttpClient Client = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false });
    internal string DirectoryRoot { get; }
    internal long Size { get; }
    private readonly string _file;
    private readonly string _url;
    private readonly string _sha1;
    internal string ObjectHash => _sha1;

    private LibraryRepair(string root, string file, long size, string url, string sha1) =>
        (DirectoryRoot, _file, Size, _url, _sha1) = (root, file, size, url, sha1);

    internal static void Collect(LaunchDiagnostics diagnostics, string root, string file, JsonNode? node)
    {
        if (File.Exists(file) || node is not JsonObject obj || diagnostics.MissingLibraries.Count >= 1024) return;
        var path = obj["path"]?.ToString();
        var hash = obj["sha1"]?.ToString();
        var url = obj["url"]?.ToString();
        if (path == null || !Regex.IsMatch(path, @"\A(?:[A-Za-z0-9_+.-]+/)+[A-Za-z0-9_+.-]+\.jar\z") ||
            path.Split('/').Any(x => x.EndsWith('.')) ||
            !string.Equals(Path.GetRelativePath(root, file).Replace('\\', '/'), path, StringComparison.Ordinal) ||
            hash is not { Length: 40 } || !hash.All(Uri.IsHexDigit) ||
            !long.TryParse(obj["size"]?.ToString(), out var size) || size is <= 0 or > 268435456 ||
            (url != "https://libraries.minecraft.net/" + path && url != "https://maven.neoforged.net/releases/" + path))
            return;
        diagnostics.MissingLibraries.Add(new(root, file, size, url, hash));
    }

    private void CheckDirectories() => CheckDirectories(DirectoryRoot, _file);

    internal static void CheckDirectories(string root, string file)
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(file)!); dir != null; dir = dir.Parent)
        {
            if (dir.LinkTarget != null || (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                throw new IOException("依赖路径包含目录链接。");
            if (dir.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) return;
        }
        throw new IOException("依赖路径越界。");
    }

    internal static async Task<int> DownloadAsync(IReadOnlyList<LibraryRepair> files, CancellationToken ct,
        HttpClient? client = null, Action<int>? progress = null, InstallTracker? tracker = null)
    {
        int failed = 0, completed = 0;
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (file, token) =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    if (await file.DownloadOneAsync(client ?? Client, timeout.Token))
                        tracker?.AddTransfer("Minecraft 支持库", file._url, file.Size, watch.Elapsed);
                }
                catch (Exception ex) when (!token.IsCancellationRequested &&
                    ex is IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException)
                {
                    Interlocked.Increment(ref failed);
                }
                var done = Interlocked.Increment(ref completed);
                if (done % (files.Count < 500 ? 5 : 50) == 0 || done == files.Count) progress?.Invoke(done);
            });
        return failed;
    }

    private async Task<bool> DownloadOneAsync(HttpClient client, CancellationToken ct)
    {
        CheckDirectories();
        if (File.Exists(_file)) return false;
        using var response = await client.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long n && n != Size) throw new IOException("依赖大小不符。");
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        CheckDirectories();
        var folder = Path.GetDirectoryName(_file)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long length = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, ct)) > 0)
                {
                    length += count;
                    if (length > Size) throw new IOException("依赖过大。");
                    sha1.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                }
                if (length != Size || !Convert.ToHexString(sha1.GetHashAndReset()).Equals(_sha1, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("依赖校验不符。");
            }
            ct.ThrowIfCancellationRequested();
            CheckDirectories();
            File.Move(temp, _file, overwrite: false);
            return true;
        }
        finally { File.Delete(temp); }
    }
}
