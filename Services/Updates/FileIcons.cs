// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Updates;

internal sealed record IconRequest(string Name, string? LocalPath, byte[]? Embedded = null, string? Project = null)
{
    internal bool? DeclaredMod { get; init; }
    internal string EnabledName => Regex.Replace(Name.Replace('\\', '/'), @"\.(disabled|old)$", "", RegexOptions.IgnoreCase);
    internal string? Kind => DeclaredMod == true ? "mod" : DeclaredMod == false ? null : EnabledName.Split('/')[0].ToLowerInvariant() switch
    {
        "mods" when EnabledName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) => "mod",
        "resourcepacks" => "resourcepack",
        "shaderpacks" => "shader",
        _ => null
    };

    internal (string Glyph, string Description) Symbol => (Kind, Path.GetExtension(EnabledName).ToLowerInvariant()) switch
    {
        ("mod", _) => ("\uE74C", "模组"),
        ("shader", _) => ("\uE706", "光影包"),
        ("resourcepack", _) => ("\uE8B9", "资源包"),
        (_, ".jar" or ".class" or ".java") => ("☕", "Java"),
        (_, ".zip" or ".7z" or ".rar" or ".gz" or ".tar" or ".mrpack" or ".nupkg") => ("\uF012", "压缩包"),
        (_, ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".svg") => ("\uEB9F", "图像"),
        (_, ".json" or ".json5" or ".jsonc" or ".toml" or ".yml" or ".yaml" or ".cfg" or ".conf" or ".ini"
            or ".properties" or ".xml" or ".mcmeta" or ".snbt") => ("\uE713", "配置"),
        (_, ".js" or ".ts" or ".zs" or ".lua" or ".py" or ".sh" or ".ps1" or ".bat" or ".cmd" or ".mcfunction"
            or ".glsl" or ".vsh" or ".fsh" or ".html" or ".css") => ("\uE943", "脚本与代码"),
        (_, ".ogg" or ".mp3" or ".wav" or ".flac") => ("\uE8D6", "音频"),
        (_, ".mp4" or ".webm" or ".avi") => ("\uE714", "视频"),
        (_, ".ttf" or ".otf" or ".woff") => ("\uE8D2", "字体"),
        (_, ".exe" or ".msi") => ("\uECAA", "应用程序"),
        (_, ".dll" or ".so" or ".dylib") => ("\uE950", "运行库"),
        (_, ".log" or ".md" or ".txt" or ".csv" or ".lang" or ".pdf") => ("\uE8A5", "文档"),
        (_, ".nbt" or ".dat" or ".mca" or ".schem" or ".schematic" or ".litematic") => ("\uE81E", "游戏数据"),
        _ => ("\uE7C3", "文件")
    };
}

internal static class FileIcons
{
    internal const int MaxBytes = 2 * 1024 * 1024;
    private static readonly string[] Logos = ["pack.png", "icon.png", "logo.png", "pack.jpg", "icon.jpg", "logo.jpg", "pack.webp", "icon.webp", "logo.webp"];
    private static readonly SemaphoreSlim Disk = new(3);

    internal static byte[]? InArchive(ZipArchive archive, string? declared, string? id)
    {
        // 仅取声明或明确约定的封面，不把贴图、物品图和任意第一张图片当作标志。
        var direct = declared?.Replace('\\', '/').TrimStart('/');
        var paths = new[] { direct, $"assets/{id}/icon.png", $"assets/{id}/logo.png" }.Concat(Logos).OfType<string>().Where(p => !string.IsNullOrWhiteSpace(p));
        var entries = archive.Entries;
        var cover = paths.Select(p => archive.GetEntry(p)).FirstOrDefault(Eligible);
        if (cover == null)
        {
            var candidates = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            cover = entries.FirstOrDefault(e => Eligible(e) && candidates.Contains(e.FullName))
                ?? entries.FirstOrDefault(e => Eligible(e) && e.FullName.Count(c => c == '/') == 1 &&
                    e.Name.Equals("pack.png", StringComparison.OrdinalIgnoreCase))
                ?? entries.FirstOrDefault(e => Eligible(e) && e.FullName.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)
                    && e.FullName.Count(c => c == '/') == 2 && e.Name is "icon.png" or "logo.png");
        }
        if (cover == null) return null;
        using var input = cover.Open();
        byte[] data = new byte[cover.Length];
        input.ReadExactly(data);
        return data;

        static bool Eligible(ZipArchiveEntry? e) => e is { Length: > 0 and <= MaxBytes };
    }

    internal static async Task<byte[]?> LocalAsync(IconRequest request, CancellationToken ct)
    {
        if (request.Embedded is { Length: > 0 and <= MaxBytes }) return request.Embedded;
        if (request.Kind == null || request.LocalPath is not { } path) return null;
        await Disk.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (Directory.Exists(path))
                {
                    if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
                    foreach (var name in Logos)
                    {
                        var file = new FileInfo(Path.Combine(path, name));
                        if (file.Exists && file.Length is > 0 and <= MaxBytes && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            using var input = file.OpenRead();
                            byte[] data = new byte[input.Length];
                            input.ReadExactly(data);
                            return data;
                        }
                    }
                    return null;
                }
                if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
                if (request.Kind == "mod" && ComponentDetails.ReadJar(path, new("", "")).Icon is { } logo) return logo;
                using var archive = ZipFile.OpenRead(path);
                return InArchive(archive, null, null);
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { return null; }
        finally { Disk.Release(); }
    }
}
