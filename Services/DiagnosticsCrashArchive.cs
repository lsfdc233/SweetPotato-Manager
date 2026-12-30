// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SweetPotatoManager.Services.Updates;

namespace SweetPotatoManager.Services.Diagnostics;

internal sealed record CrashLaunch(LaunchDiagnostics? Plan, string[] Stages, string Player, string? VersionPath = null)
{
    private readonly Regex? _identity = string.IsNullOrWhiteSpace(Player) ? null :
        new Regex(@"(?<![A-Za-z0-9_])" + Regex.Escape(Player) + @"(?![A-Za-z0-9_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal string Anonymize(string text) => _identity?.Replace(text, "[玩家]") ?? text;
}

/// <summary>仅导出本轮证据。所有条目均使用管理器生成的文件名，不复制原始配置、脚本和模组。</summary>
internal static class CrashArchive
{
    internal static CrashReport Save(string root, CrashReport report, List<CrashDocument> files,
        string output, CrashLaunch launch, CancellationToken ct)
    {
        string? temporary = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            var dir = Path.Combine(root, "错误报告");
            if (!CrashReader.LocalDirectory(root)) throw new IOException();
            var folder = new DirectoryInfo(dir);
            if (folder.LinkTarget != null) throw new IOException();
            folder.Create();
            if (!CrashReader.LocalDirectory(dir)) throw new IOException();

            var suffix = Guid.NewGuid().ToString("N")[..8];
            var name = $"错误报告-{DateTime.Now:yyyy-MM-dd_HH.mm.ss}-{suffix}";
            var path = Path.Combine(dir, name + ".zip");
            var temp = path + ".partial";
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporary = temp;
                using var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, Encoding.UTF8);
                void Write(string entry, string text)
                {
                    ct.ThrowIfCancellationRequested();
                    // 高度重复的日志也应能通过导入器的压缩比限制。
                    var compression = text.Length > 160_000 ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
                    using var writer = new StreamWriter(zip.CreateEntry(entry, compression).Open(), new UTF8Encoding(false));
                    writer.Write(entry.EndsWith(".json", StringComparison.Ordinal) ? text : launch.Anonymize(text));
                }
                int index = 0;
                foreach (var file in files)
                {
                    string key = file.Name.Split(" #")[0];
                    string entry = key switch
                    {
                        "latest.log" or "debug.log" => key,
                        "JVM 错误报告" => "hs_err_pid.log",
                        _ => $"crash-{++index}.txt"
                    };
                    Write(entry, file.Text);
                }
                Write("游戏崩溃前的输出.txt", output.Length > 0 ? CrashPrivacy.Redact(output, ct) : "未捕获到游戏输出。");
                Write("管理器启动器日志.txt", CrashPrivacy.Redact(string.Join(Environment.NewLine, launch.Stages), ct)
                    + $"\n[SPCM] Minecraft exit {report.ExitCode}");
                Write("启动脚本（已脱敏）.txt", Arguments(launch.Plan?.Parameters));
                Write("环境与启动信息.txt", EnvironmentInfo(report, launch.Plan));
                Write("模组列表.txt", ModList(root, ct));
                var version = VersionInfo(root, launch);
                if (version != null) Write("SweetPotatoClient.json", version);
                Write("管理器诊断.txt", CrashPresentation.Format(report));
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path);
            temporary = null;
            return report with { ExportPath = path };
        }
        catch (Exception ex)
        {
            var why = ex is OperationCanceledException ? "生成错误报告超时。" : "未能保存错误报告，请检查目录权限和剩余空间。";
            return report with { Warnings = [.. report.Warnings, why] };
        }
        finally
        {
            if (temporary != null)
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }
    }

    private static string EnvironmentInfo(CrashReport report, LaunchDiagnostics? plan) => CrashPrivacy.Redact($"""
        SweetPotatoClient-Manager {AppInfo.Version}
        启动时间 {report.StartedAt:O}
        运行时间 {report.Elapsed}
        退出码 {report.ExitCode}
        操作系统 {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}
        处理器逻辑核心 {Environment.ProcessorCount}
        管理器运行时 {RuntimeInformation.FrameworkDescription}
        加载器 {report.Loader}
        Java {plan?.Java?.Identity ?? "未知"}
        最大堆内存 {plan?.Parameters?.MemoryMb} MiB
        类路径项 {plan?.Parameters?.ClasspathCount}
        模块路径项 {plan?.Parameters?.ModulePathCount}
        日志已过滤常见敏感信息。进程输出只保留末尾 512 行，较大文件可能截短。分享前请自行复核。
        """);

    private static string Arguments(LaunchParameters? plan)
    {
        if (plan == null) return "未记录启动参数。";
        var lines = new List<string> { "仅列出诊断相关参数，不能用于启动。", plan.MainClass };
        lines.AddRange(plan.JvmArgs.Where(arg => Regex.IsMatch(arg, @"^-(?:Xm[sx]\d+[kKmMgG]|XX:\+Use\w+GC)$")));
        for (int i = 0; i + 1 < plan.GameArgs.Length; i++)
        {
            var key = plan.GameArgs[i];
            if (key is "--launchTarget" or "--fml.mcVersion" or "--fml.neoForgeVersion" or "--fml.forgeVersion"
                or "--fml.fmlVersion" or "--width" or "--height" or "--assetIndex")
            {
                var value = plan.GameArgs[++i];
                if (Regex.IsMatch(value, @"^[\w.+-]{1,80}$")) lines.Add($"{key} {value}");
            }
        }
        return CrashPrivacy.Redact(string.Join(Environment.NewLine, lines));
    }

    private static string ModList(string root, CancellationToken ct)
    {
        var list = new StringBuilder("状态\t文件名\t模组 ID\t加载器\tMinecraft\t模组版本\n");
        try
        {
            string dir = Path.Combine(root, "mods");
            if (!Directory.Exists(dir)) return "未找到 mods 目录。";
            if (!CrashReader.LocalDirectory(dir)) return "跳过非本地或链接目录。";
            var files = new DirectoryInfo(dir).EnumerateFiles()
                .Where(f => Planner.Mod("mods/" + f.Name) || f.Name.EndsWith(".jar.old", StringComparison.OrdinalIgnoreCase))
                .Take(2049).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (++count > 2048) { list.AppendLine("仅列出 2048 个文件。"); break; }
                if (!CrashReader.LocalFile(file.FullName)) continue;
                var status = file.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ? "启用" : "停用";
                var mod = ComponentDetails.ReadJar(file.FullName, new(file.Name, ""), false);
                static string Cell(string? s) => s is { Length: > 0 and <= 160 } && !s.Any(char.IsControl) ? s : "-";
                list.AppendLine($"{status}\t{file.Name}\t{Cell(mod.Id)}\t{Cell(mod.Loader)}\t{Cell(mod.Minecraft)}\t{Cell(mod.ModVersion)}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            list.AppendLine("部分模组无法读取。");
        }
        return CrashPrivacy.Redact(list.ToString(), ct);
    }

    private static string? VersionInfo(string root, CrashLaunch launch)
    {
        try
        {
            var file = new FileInfo(launch.VersionPath ?? Path.Combine(root, "SweetPotatoClient.json"));
            if (!string.Equals(file.DirectoryName, Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase)
                || !file.Exists || !CrashReader.LocalFile(file.FullName) || file.Length > 2 << 20) return null;
            using var stream = file.OpenRead();
            using var json = JsonDocument.Parse(stream);
            var obj = json.RootElement;
            string? Safe(JsonElement node, string name) =>
                node.TryGetProperty(name, out var val) && val.ValueKind == JsonValueKind.String &&
                val.GetString() is { Length: <= 180 } text && Regex.IsMatch(text, @"^[\w.:+-]+$")
                    ? launch.Anonymize(CrashPrivacy.Redact(text)) : null;
            var libraries = obj.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array
                ? libs.EnumerateArray().Take(2048).Select(x => new { name = Safe(x, "name") }).ToArray() : [];
            return JsonSerializer.Serialize(new
            {
                id = Safe(obj, "id"), inheritsFrom = Safe(obj, "inheritsFrom"), mainClass = Safe(obj, "mainClass"),
                assets = Safe(obj, "assets"), libraries
            }, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
