// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Updates;

public sealed record ComponentDetails(string Title, string Version, byte[]? Icon = null, string? Id = null)
{
    public string? Loader { get; init; }
    public string? Minecraft { get; init; }
    public string? ModVersion { get; init; }

    public static void Load(UpdatePlan plan, UpdateStore store, CancellationToken ct)
    {
        // 相同 Git 对象可在本机其它位置存在，例如仓库的图标测试目录。
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in plan.Items)
        {
            ct.ThrowIfCancellationRequested();
            var artifact = item.Desired ?? item.Local;
            var info = FromName(item.Name, artifact);
            if (item.Desired != null && item.Desired.Blob != item.Local?.Blob)
                item.Cached = UpdateStore.Verified(store.ObjectPath(item.Desired.Blob), item.Desired);
            if (artifact != null && UpdateStore.IsOid(artifact.Blob) && FilePreview.Supports(item.Name))
            {
                var path = item.Before != null && item.Local?.Blob == artifact.Blob
                    ? store.Resolve(item.Before) : store.ObjectPath(artifact.Blob);
                if (File.Exists(path)) known[artifact.Blob] = path;
                item.IconPath = path;
                item.PreviewRoot = store.Root;
                if (Planner.Mod(item.Name)) info = ReadJar(path, info);
            }
            item.Info = info;
        }
        foreach (var item in plan.Items)
            if (item.Desired is { } desired && known.TryGetValue(desired.Blob, out var copy)) item.IconPath = copy;
        foreach (var item in plan.Items.Where(x => x.Kind == Change.Add && x.Counterpart != null))
        {
            var prior = item.Counterpart!.Info;
            // 旧图标可以复用，版本标签不能取自被替换的旧文件。
            item.Info = item.Info with { Icon = item.Info.Icon ?? prior.Icon,
                Title = item.Desired?.DisplayName ?? prior.Title };
        }
    }

    public static ComponentDetails FromName(string path, Artifact? file)
    {
        if (!Planner.Mod(path)) return new(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "");
        var stem = Path.GetFileNameWithoutExtension(Planner.EnabledPath(path));
        var name = Regex.Replace(stem, @"^(?:\[[^\]]+\]|【[^】]+】)\s*", "");
        var versions = Regex.Matches(name, @"(?:^|[-_+ ])v?(\d+(?:\.\d+)+(?:-(?:alpha|beta|rc)(?:\d+)?(?:\.\d+)*)?)",
            RegexOptions.IgnoreCase);
        var version = file?.Version;
        if (versions.Count != 0)
        {
            var candidates = versions.Select(x => x.Groups[1].Value).ToArray();
            version ??= candidates[^1];
            if (versions[0].Index > 0) name = name[..versions[0].Index];
            name = Regex.Replace(name, @"[-_]mc\d+\.\d+(?:\.\d+)?$", "", RegexOptions.IgnoreCase);
        }
        name = Regex.Replace(name, @"[-_](neoforge|forge|fabric|mc)$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"[-_]+", " ").Trim();
        if (name.Length == 0) name = stem;
        if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
        return new(string.IsNullOrWhiteSpace(file?.DisplayName) ? name : file.DisplayName,
            string.IsNullOrWhiteSpace(version) ? "版本未知" : version);
    }

    internal static ComponentDetails ReadJar(string path, ComponentDetails fallback, bool readIcon = true)
    {
        if (!File.Exists(path)) return fallback;
        try { return FromJar(path, fallback, readIcon); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or NotSupportedException or InvalidOperationException or ArgumentException or RegexMatchTimeoutException)
        {
            // Optional descriptors must never block recovery.
            return fallback;
        }
    }

    private static ComponentDetails FromJar(string path, ComponentDetails fallback, bool readIcon)
    {
        using var zip = ZipFile.OpenRead(path);
        string? Text(string entry)
        {
            if (zip.GetEntry(entry) is not { Length: > 0 and <= 262144 } file) return null;
            using var stream = file.Open();
            byte[] bytes = new byte[file.Length];
            stream.ReadExactly(bytes);
            return System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
        string? title = null, version = null, logo = null, id = null;
        string? loader = null, minecraft = null;
        var neo = Text("META-INF/neoforge.mods.toml");
        if ((neo ?? Text("META-INF/mods.toml")) is { } toml)
        {
            var block = toml.Split("[[mods]]", StringSplitOptions.None);
            if (block.Length >= 2)
            {
                loader = neo != null ? "NeoForge" : "Forge";
                var section = block[1].Split("[[", 2)[0];
                string? Value(string key)
                {
                    var match = Regex.Match(section, "(?m)^[ \\t]*" + key + "[ \\t]*=[ \\t]*[\"']([^\"'\\r\\n]+)",
                        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                    return match.Success ? match.Groups[1].Value : null;
                }
                if (block.Length == 2) id = Value("modId");
                foreach (var dependency in toml.Split("[[dependencies.", StringSplitOptions.None).Skip(1))
                {
                    var entry = dependency.Split("[[", 2)[0];
                    if (!Regex.IsMatch(entry, """(?im)^\s*modId\s*=\s*["']minecraft["']""")) continue;
                    minecraft = Regex.Match(entry, """(?im)^\s*versionRange\s*=\s*["']([^"'\r\n]+)""").Groups[1].Value;
                    break;
                }
                title = Value("displayName");
                version = Value("version");
                logo = Value("logoFile") ?? Regex.Match(block[0], """(?m)^[ \t]*logoFile\s*=\s*["']([^"'\r\n]+)""").Groups[1].Value;
            }
        }
        else if (Text("fabric.mod.json") is { } json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var identifier)) { id = identifier.GetString(); loader = "Fabric"; }
            if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object &&
                depends.TryGetProperty("minecraft", out var mc))
                minecraft = mc.ValueKind == JsonValueKind.Array ? string.Join(" / ", mc.EnumerateArray().Select(x => x.ToString())) : mc.ToString();
            if (root.TryGetProperty("name", out var name)) title = name.GetString();
            if (root.TryGetProperty("version", out var v)) version = v.GetString();
            if (root.TryGetProperty("icon", out var image))
            {
                if (image.ValueKind == JsonValueKind.String) logo = image.GetString();
                else if (image.ValueKind == JsonValueKind.Object)
                    logo = image.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.String)
                        .OrderBy(x => int.TryParse(x.Name, out var size) ? Math.Abs((long)size - 96) : long.MaxValue)
                        .Select(x => x.Value.GetString()).FirstOrDefault();
            }
        }
        if (version?.Contains("${") == true)
            version = Text("META-INF/MANIFEST.MF")?.Split('\n')
                .FirstOrDefault(x => x.StartsWith("Implementation-Version: "))?[24..].Trim();
        if (string.IsNullOrWhiteSpace(minecraft) && loader != null)
            minecraft = Regex.Match(fallback.Title, @"(?<!\d)1\.\d{1,2}(?:\.\d{1,2})?(?!\d)").Value;
        if (minecraft?.StartsWith('[') == true && minecraft.EndsWith(']') && !minecraft.Contains(','))
            minecraft = minecraft[1..^1];
        if (minecraft?.StartsWith('[') == true && minecraft.EndsWith(",)", StringComparison.Ordinal))
            minecraft = minecraft[1..^2] + "+";
        var icon = readIcon ? FileIcons.InArchive(zip, logo, id) : null;
        return new(string.IsNullOrWhiteSpace(title) ? fallback.Title : title,
            string.IsNullOrWhiteSpace(version) ? fallback.Version : version, icon, id)
        {
            Loader = loader, Minecraft = minecraft,
            ModVersion = string.IsNullOrWhiteSpace(version) || version.Contains("${") ? null : version
        };
    }
}
