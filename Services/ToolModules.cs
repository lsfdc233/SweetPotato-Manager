// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace SweetPotatoManager.Services;

internal sealed record ToolModule(Guid Id, string Name, string Version, string Author, string Description, string Folder)
{
    public string Icon => Path.Combine(Folder, "icon.svg");
    public string Background => Path.Combine(Folder, File.Exists(Path.Combine(Folder, "background.png")) ? "background.png" : "backgrand.png");
    public string Library => Path.Combine(Folder, "module.dll");

    public byte[] ReadLibrary()
    {
        var file = new FileInfo(Library);
        if (!file.Exists || file.Length is <= 0 or > ToolModules.MaxFile ||
            file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("模块缺少可用的 module.dll，请向作者索取完整 ZIP。");
        return File.ReadAllBytes(Library);
    }

    public static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

internal sealed class ToolModules(string root)
{
    internal const int MaxFile = 32 * 1024 * 1024;
    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)", RegexOptions.IgnoreCase);
    public string PathFor(Guid id) => Path.Combine(root, id.ToString("N"));

    private static ToolModule Read(string folder)
    {
        var file = new FileInfo(Path.Combine(folder, "metadata.yaml"));
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) || !file.Exists ||
            file.Length is <= 0 or > 32768 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("ZIP 根目录需要 metadata.yaml 文件。");

        // Only a flat mapping of scalars. No object activation, aliases or recursive structures.
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var input = file.OpenText();
        var parser = new Parser(input);
        parser.Consume<StreamStart>();
        parser.Consume<DocumentStart>();
        parser.Consume<MappingStart>();
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            if (!fields.TryAdd(parser.Consume<Scalar>().Value, parser.Consume<Scalar>().Value.Trim()))
                throw new InvalidDataException("metadata.yaml 存在重复字段。");
        }
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();

        string Field(string key, int limit)
        {
            if (!fields.TryGetValue(key, out var value) || value.Length == 0 || value.Length > limit)
                throw new InvalidDataException($"请检查 metadata.yaml 中的 {key}，长度应为 1 至 {limit} 个字符。");
            return value;
        }
        var uuid = Field("uuid", 36);
        if (!(Guid.TryParseExact(uuid, "N", out var id) || Guid.TryParseExact(uuid, "D", out id)) || id == Guid.Empty)
            throw new InvalidDataException("uuid 必须为非零的 32 位十六进制 UUID，可带连字符。");
        return new(id, Field("name", 80), Field("version", 48), Field("author", 120), Field("description", 2048), folder);
    }

    internal IEnumerable<ToolModule> Installed()
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var id)) continue;
            ToolModule module;
            try { module = Read(folder); }
            catch (Exception ex) when (ex is YamlException or IOException or InvalidDataException or UnauthorizedAccessException)
            { continue; }
            if (module.Id == id) yield return module;
        }
    }

    internal ToolModule Install(string archive)
    {
        if (!Path.GetExtension(archive).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择一个模块 ZIP 文件。");
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count is 0 or > 512) throw new InvalidDataException("模块文件数量异常。");
        Directory.CreateDirectory(root);
        var stage = Directory.CreateDirectory(Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N")));
        try
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long remaining = 96 * 1024 * 1024;
            var buffer = new byte[81920];
            foreach (var entry in zip.Entries)
            {
                var relative = entry.FullName.Replace('\\', '/');
                var path = relative.TrimEnd('/');
                if (path.Length is 0 or > 190 || !paths.Add(path) || path.Split('/').Any(part =>
                    part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Reserved.IsMatch(part)) ||
                    ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                    (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("ZIP 包含非法路径、链接或重复文件。");
                if (relative.EndsWith('/')) continue;
                if (entry.Length > MaxFile || entry.Length > remaining) throw new InvalidDataException("模块文件过大。");
                var target = Path.Combine(stage.FullName, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var source = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                int count;
                while ((count = source.Read(buffer)) > 0)
                {
                    if ((remaining -= count) < 0 || output.Position + count > entry.Length)
                        throw new InvalidDataException("解压大小超出声明。");
                    output.Write(buffer, 0, count);
                }
                if (output.Position != entry.Length) throw new InvalidDataException("模块文件不完整。");
            }
            ToolModule module;
            try { module = Read(stage.FullName); }
            catch (YamlException ex) { throw new InvalidDataException("metadata.yaml 格式无效，请检查模块信息。", ex); }
            var destination = PathFor(module.Id);
            if (Directory.Exists(destination)) throw new InvalidDataException("此 UUID 的模块已安装，未覆盖原文件。");
            Directory.Move(stage.FullName, destination);
            return module with { Folder = destination };
        }
        finally
        {
            if (Directory.Exists(stage.FullName)) Directory.Delete(stage.FullName, true);
        }
    }
}
