// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services;

internal sealed record LicenseDocument(string Name, string FilePath, string? Type = null, Uri? Repository = null)
{
    internal bool Markdown => !Path.GetExtension(FilePath).Equals(".txt", StringComparison.OrdinalIgnoreCase)
        && Path.HasExtension(FilePath);

    internal string Read()
    {
        try { return File.ReadAllText(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"无法打开 {Path.GetFileName(FilePath)}，请检查安装文件是否完整。";
        }
    }
}

internal static class LicenseCatalog
{
    internal static IReadOnlyList<LicenseDocument> Load(string root)
    {
        var license = Path.Combine(root, "LICENSE");
        List<LicenseDocument> result =
        [
            new("开源许可证", license, Identify(license)),
            new("贡献者", Path.Combine(root, "ACKNOWLEDGEMENTS.md")),
            new("通知", Path.Combine(root, "NOTICE"))
        ];
        var folder = Path.Combine(root, "licenses");
        Dictionary<string, Uri> links = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var map = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "repositories.json")));
            if (map.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var pair in map.RootElement.EnumerateObject())
                    if (pair.Value.ValueKind == JsonValueKind.String &&
                        ManagerReleaseNotes.SafeUrl(pair.Value.GetString()) is { Query: "", Fragment: "" } uri)
                        links[pair.Name] = uri;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        try
        {
            foreach (var file in Directory.GetFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetExtension(file).ToLowerInvariant() is not (".txt" or ".md" or ".markdown")) continue;
                var name = Path.GetFileNameWithoutExtension(file);
                result.Add(new(name, file, Identify(file), links.GetValueOrDefault(name)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }

    private static string Identify(string path)
    {
        try
        {
            using var reader = File.OpenText(path);
            var buffer = new char[4096];
            string text = Regex.Replace(new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length)), @"\s+", " ").ToUpperInvariant();
            if (text.Contains("GNU GENERAL PUBLIC LICENSE VERSION 3")) return "GPL-3.0";
            if (text.Contains("GNU GENERAL PUBLIC LICENSE VERSION 2")) return "GPL-2.0";
            if (text.Contains("GNU LESSER GENERAL PUBLIC LICENSE VERSION 3")) return "LGPL-3.0";
            if (text.Contains("APACHE LICENSE VERSION 2.0")) return "Apache License 2.0";
            if (text.Contains("MIT LICENSE") || text.Contains("PERMISSION IS HEREBY GRANTED, FREE OF CHARGE")) return "MIT License";
            if (text.Contains("BSD 3-CLAUSE")) return "BSD 3-Clause";
            if (text.Contains("BSD 2-CLAUSE")) return "BSD 2-Clause";
            var id = Regex.Match(text, @"SPDX-LICENSE-IDENTIFIER:\s*([\w.+-]+)");
            return id.Success ? id.Groups[1].Value : "详见许可原文";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "文件不可读"; }
    }
}
