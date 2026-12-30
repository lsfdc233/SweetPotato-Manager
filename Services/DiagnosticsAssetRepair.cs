// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Diagnostics;

internal sealed partial class LibraryRepair
{
    internal static bool LocalMusic(string name) =>
        name.StartsWith("minecraft/sounds/music/", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("minecraft/sounds/records/", StringComparison.OrdinalIgnoreCase);

    internal static LibraryRepair? ForIndex(string root, string id, JsonNode? node)
    {
        if (node is not JsonObject obj || !Regex.IsMatch(id, @"\A[0-9]{1,8}\z") ||
            obj["sha1"]?.ToString() is not { Length: 40 } hash || !hash.All(Uri.IsHexDigit) ||
            !long.TryParse(obj["size"]?.ToString(), out long size) || size is <= 0 or > 16777216)
            return null;
        var url = $"https://piston-meta.mojang.com/v1/packages/{hash}/{id}.json";
        return obj["url"]?.ToString() == url
            ? new(root, Path.Combine(root, "indexes", id + ".json"), size, url, hash)
            : null;
    }

    // 只从校验过的官方索引生成对象地址。对象名不参与本地路径计算。
    internal async Task<List<LibraryRepair>> MissingObjectsAsync(CancellationToken ct, HttpClient? client = null)
    {
        CheckDirectories();
        if (!File.Exists(_file)) await DownloadOneAsync(client ?? Client, ct);
        if (new FileInfo(_file).Length != Size) throw new IOException("本地资源索引版本不同，已保留。");
        var bytes = await File.ReadAllBytesAsync(_file, ct);
        if (!Convert.ToHexString(SHA1.HashData(bytes)).Equals(_sha1, StringComparison.OrdinalIgnoreCase))
            throw new IOException("本地资源索引与清单不符，已保留。");
        using var index = JsonDocument.Parse(bytes);
        if (index.RootElement.ValueKind != JsonValueKind.Object ||
            !index.RootElement.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("资源索引无效。");
        var files = new Dictionary<string, LibraryRepair>();
        var localOnly = new HashSet<string>();
        long total = 0;
        foreach (var item in objects.EnumerateObject())
        {
            ct.ThrowIfCancellationRequested();
            var value = item.Value;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("hash", out var h) ||
                h.ValueKind != JsonValueKind.String || h.GetString() is not { Length: 40 } hash ||
                !hash.All(Uri.IsHexDigit) || !value.TryGetProperty("size", out var length) ||
                length.ValueKind != JsonValueKind.Number || !length.TryGetInt64(out var size) ||
                size is <= 0 or > 268435456 || (total += size) > 4294967296)
                throw new InvalidDataException("资源索引条目无效。");
            hash = hash.ToLowerInvariant();
            if (LocalMusic(item.Name))
            {
                localOnly.Add(hash);
                continue;
            }
            var path = Path.Combine(DirectoryRoot, "objects", hash[..2], hash);
            if (!File.Exists(path))
                files.TryAdd(hash, new(DirectoryRoot, path, size,
                    $"https://resources.download.minecraft.net/{hash[..2]}/{hash}", hash));
        }
        foreach (var key in localOnly) files.Remove(key);
        return files.Values.ToList();
    }
}
