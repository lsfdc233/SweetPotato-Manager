// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SweetPotatoManager.Services.Diagnostics;

// 清单随管理器编译，外部整合包不能指定目标路径或覆盖摘要。
internal static class NeoForgeRuntime
{
    internal const string Version = "21.1.264";
    internal const string Issue = "neoforge-install";
    internal const string Folder = "NeoForge-" + Version;
    private const string Snapshot = "0d4e9f07481b24b03b054bef880a3cd1d1d5d7ec";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { MaxResponseContentBufferSize = 32 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(90) };
    private static readonly Lazy<(string Relative, string Digest)[]> Manifest = new(ReadManifest);

    private static (string Relative, string Digest)[] ReadManifest()
    {
        using var stream = typeof(NeoForgeRuntime).Assembly.GetManifestResourceStream("NeoForge.sha256")
            ?? throw new InvalidDataException("缺少 NeoForge 运行库清单。");
        using var reader = new StreamReader(stream);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split("  ", 2);
            if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit) ||
                !parts[1].EndsWith(".jar", StringComparison.Ordinal) || Path.IsPathRooted(parts[1]) ||
                parts[1].Split('/').Any(x => x is "" or "." or ".." || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                !files.TryAdd(parts[1], parts[0]))
                throw new InvalidDataException("NeoForge 清单包含无效文件。");
        }
        if (files.Count != 110 || Outputs.Any(x => files.GetValueOrDefault(x.Relative) != x.Digest))
            throw new InvalidDataException("NeoForge 运行库清单不完整。");
        return files.Select(x => (x.Key, x.Value)).ToArray();
    }

    // 处理器生成的库并不在合并后 JSON 的 classpath 中。
    internal static readonly (string Relative, string Digest)[] Outputs =
    [
        ("net/neoforged/neoforge/21.1.264/neoforge-21.1.264-client.jar", "022187E63A4D16902D5FA4E9661F325E5051930CE88FC2DC623DC1F99776239F"),
        ("net/neoforged/neoforge/21.1.264/neoforge-21.1.264-universal.jar", "DD8680641AD05F3D796A77829C682EE999E3907E3DAE77074C39EE804DC33411"),
        ("net/minecraft/client/1.21.1-20240808.144430/client-1.21.1-20240808.144430-srg.jar", "A649BD3CE77F122D0F83AE1B37B4B303E662470F928B9BEE5FBC76580805FFD4"),
        ("net/minecraft/client/1.21.1-20240808.144430/client-1.21.1-20240808.144430-extra.jar", "FD02F80F4EEC9DFAA1714CB62595D013CBAC03D52D19DD0623D1922B999C40B7")
    ];

    internal static bool Required(JsonObject json)
    {
        if (json["arguments"] is not JsonObject arguments || arguments["game"] is not JsonArray args) return false;
        string? Arg(string key)
        {
            for (var i = 0; i + 1 < args.Count; i++)
                if (args[i]?.ToString() == key) return args[i + 1]?.ToString();
            return null;
        }
        return Arg("--fml.neoForgeVersion") == Version && Arg("--fml.mcVersion") == "1.21.1"
            && Arg("--fml.neoFormVersion") == "20240808.144430";
    }

    private static bool Matches(string path, string digest)
    {
        if (!File.Exists(path)) return false;
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input)) == digest;
    }

    internal static string? Missing(string root)
    {
        foreach (var entry in Outputs)
        {
            var path = Path.Combine(root, "libraries", entry.Relative);
            try { if (!Matches(path, entry.Digest)) return path; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return path; }
        }
        return null;
    }

    internal static Task EnsureAsync(MinecraftVersion version, string? configuredJava,
        Action<int, string> progress, CancellationToken ct, InstallTracker? tracker = null) => Task.Run(async () =>
    {
        var json = JsonNode.Parse(await File.ReadAllTextAsync(version.JsonPath, ct)) as JsonObject
            ?? throw new InvalidDataException("整合包版本清单无效。");
        if (!Required(json)) return;
        await RestoreAsync(version.Directory, version.Root, Manifest.Value, progress, ct, tracker, Http);
        if (Missing(version.Root) != null) throw new IOException("NeoForge 运行库复检失败。");
    }, ct);

    internal static async Task RestoreAsync(string source, string root,
        (string Relative, string Digest)[] files, Action<int, string> progress,
        CancellationToken ct, InstallTracker? tracker, HttpClient http)
    {
        int done = 0;
        void Report(string step) => progress(done * 100 / files.Length, $"{step} {done}/{files.Length}");
        Report("检查 NeoForge 支持库");
        foreach (var entry in files)
        {
            ct.ThrowIfCancellationRequested();
            var relative = "libraries/" + entry.Relative;
            var target = Path.Combine(root, relative);
            LibraryRepair.CheckDirectories(root, target);
            if (new FileInfo(target).LinkTarget != null) throw new IOException("目标库不能为链接。");
            if (!Matches(target, entry.Digest))
            {
                var local = Path.Combine(source, Folder, relative);
                LibraryRepair.CheckDirectories(source, local);
                if (new FileInfo(local).LinkTarget != null) throw new IOException("随包运行库不能为链接。");
                var bundled = Matches(local, entry.Digest);
                Report(bundled ? "释放 NeoForge 支持库" : "从整合包仓库补全支持库");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    if (bundled) File.Copy(local, temp);
                    else
                    {
                        // 兼容旧快照的断点续装，同样只允许内置清单校验通过的文件。
                        var url = $"{AppInfo.ClientRepositoryApi}/raw/{Folder}/{relative}?ref={Snapshot}";
                        var watch = Stopwatch.StartNew();
                        var bytes = await http.GetByteArrayAsync(url, ct);
                        await File.WriteAllBytesAsync(temp, bytes, ct);
                        tracker?.AddTransfer("整合包运行库", url, bytes.Length, watch.Elapsed);
                    }
                    if (!Matches(temp, entry.Digest)) throw new InvalidDataException("文件 SHA-256 不一致。");
                    ct.ThrowIfCancellationRequested();
                    if (File.Exists(target))
                        File.Replace(temp, target, target + ".spcm-" + Guid.NewGuid().ToString("N") + ".bak");
                    else File.Move(temp, target);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException
                    or UnauthorizedAccessException or OperationCanceledException or InvalidDataException)
                {
                    throw new IOException($"支持库 {done + 1}/{files.Length} 安装失败（{Path.GetFileName(target)}）：{ex.Message}。请点击继续安装。", ex);
                }
                finally { File.Delete(temp); }
            }
            done++;
            Report("已检查 NeoForge 支持库");
        }
    }

}
