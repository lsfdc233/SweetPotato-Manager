// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Text;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip;

namespace SweetPotatoManager.Services.Diagnostics;

public sealed record CrashInput(CrashDocument[] Documents, string[] Warnings);

/// <summary>只读本地报告。压缩包逐条解码，不解包、不递归、不运行报告附带的脚本。</summary>
public static class CrashReader
{
    public static Task<CrashInput> ReadAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Task.Run(() => new Reader(ct).Read(paths), ct);
    }

    /// <summary>进程退出时只看本轮写入的本地日志；不打开压缩文件，不回读偏移之前的内容。</summary>
    internal static Task<CrashInput> ReadSessionAsync(IEnumerable<string> paths,
        IReadOnlyDictionary<string, long> offsets, CancellationToken ct, List<CrashDocument>? archive = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(offsets);
        return Task.Run(() => new Reader(ct, archive).Read(paths, offsets), ct);
    }

    internal static bool LocalDirectory(string path) => Reader.IsLocal(Path.GetFullPath(path), true);
    internal static bool LocalFile(string path) => Reader.IsLocal(Path.GetFullPath(path));

    private const int MaxFiles = 16, MaxEntries = 256;
    private const int MaxArchive = 32 << 20, MaxMember = 32 << 20, MaxExpanded = 64 << 20;
    private const int SampleSize = 512 << 10, HeadSize = SampleSize / 4, TailSize = SampleSize - HeadSize;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Chinese = CodePagesEncodingProvider.Instance.GetEncoding(936)!;

    private sealed class Reader(CancellationToken ct, List<CrashDocument>? archive = null)
    {
        private long _extraBudget = 8 << 20;
        private readonly List<CrashDocument> _documents = [];
        private readonly HashSet<string> _warnings = [];
        private readonly byte[] _buffer = new byte[64 << 10], _sample = new byte[SampleSize];
        private int _remainingBytes = 6 << 20, _expanded;
        private bool Full => _documents.Count >= MaxFiles || _remainingBytes <= 0;

        internal CrashInput Read(IEnumerable<string> paths, IReadOnlyDictionary<string, long>? offsets = null)
        {
            int count = 0;
            foreach (var source in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (++count > MaxFiles || Full)
                {
                    _warnings.Add("达到导入上限，已略过其余文件。请分批导入。");
                    break;
                }
                try
                {
                    if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException();
                    var path = Path.GetFullPath(source);
                    var name = Path.GetFileName(path);
                    var extension = Path.GetExtension(name).ToLowerInvariant();
                    if (extension is not (".log" or ".txt") && (offsets != null || extension is not (".gz" or ".zip")))
                    {
                        _warnings.Add("已忽略不支持的文件。请选择 LOG、TXT、ZIP 或 GZ 格式。");
                        continue;
                    }
                    if (!IsLocal(path))
                    {
                        _warnings.Add("只支持本地普通文件，请先将报告复制到本机。");
                        continue;
                    }
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    switch (extension)
                    {
                        case ".zip" or ".gz" when file.Length > MaxArchive:
                            _warnings.Add("压缩文件超过 32 MiB，请单独导入需要分析的日志。");
                            break;
                        case ".zip":
                            ReadZip(file);
                            break;
                        case ".gz":
                            using (var gz = new GZipStream(file, CompressionMode.Decompress))
                                ReadStream(gz, Path.GetFileNameWithoutExtension(name));
                            break;
                        case ".log" or ".txt":
                            ReadFile(file, name, offsets?.GetValueOrDefault(path) ?? 0);
                            break;
                    }
                }
                catch (Exception error) when (error is IOException or InvalidDataException or SharpZipBaseException
                                              or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                              or InvalidOperationException or OverflowException)
                {
                    // 异常消息可能包含完整路径或归档内文件名，不回传。
                    _warnings.Add("有文件不可读、格式损坏或已加密。请检查文件后重新导入。");
                }
            }
            ct.ThrowIfCancellationRequested();
            if (offsets == null && _documents.Count == 0) _warnings.Add("没有可分析的文本日志或崩溃报告。");
            return new([.. _documents], [.. _warnings]);
        }

        internal static bool IsLocal(string path, bool directory = false)
        {
            // 先从盘符逐层检查，不能先探测穿过目录联接的终点。
            if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                path.AsSpan(Path.GetPathRoot(path)!.Length).Contains(':') ||
                new DriveInfo(path).DriveType == DriveType.Network) return false;
            const FileAttributes excluded = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device;
            for (int i = Path.GetPathRoot(path)!.Length; i < path.Length; i++)
                if (path[i] == Path.DirectorySeparatorChar && (File.GetAttributes(path[..i]) & excluded) != 0)
                    return false;
            return (File.GetAttributes(path) & (excluded | FileAttributes.Directory)) ==
                (directory ? FileAttributes.Directory : 0);
        }

        private void ReadFile(FileStream file, string name, long offset)
        {
            long end = file.Length;
            if (offset < 0 || offset >= end) return;
            file.Position = offset;
            long length = end - offset;
            int size = (int)Math.Min(length, SampleSize);
            if (length > size)
            {
                file.ReadExactly(_sample, 0, HeadSize);
                file.Position = end - TailSize;
                file.ReadExactly(_sample, HeadSize, TailSize);
            }
            else file.ReadExactly(_sample, 0, size);
            int count = _documents.Count;
            Add(name, size, length > size);
            if (archive == null || _documents.Count == count) return;

            // 同一个文件句柄、同一个退出时长度。分析只取首尾，导出尽量保留中段。
            var doc = _documents[^1];
            archive.Add(doc);
            if (length <= size) return;
            if (length > _extraBudget)
            {
                _warnings.Add("长日志超出归档预算，错误报告仅保留其首尾。");
                return;
            }
            _extraBudget -= length;
            var bytes = new byte[length];
            file.Position = offset;
            file.ReadExactly(bytes);
            archive[^1] = doc with { Text = CrashPrivacy.Redact(Decode(bytes, false), ct) };
        }

        private void ReadZip(Stream file)
        {
            // 顺序读取本地文件头，避免载入整个中央目录后才检查成员数量。
            using var zip = new ZipInputStream(file, StringCodec.FromEncoding(Chinese));
            int entries = 0;
            while (zip.GetNextEntry() is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                if (++entries > MaxEntries || Full)
                {
                    _warnings.Add("压缩包文件过多或可分析的文本已达上限，已略过剩余内容。");
                    return;
                }
                if (entry.IsCrypted || !zip.CanDecompressEntry)
                {
                    _warnings.Add("遇到加密或不支持的压缩格式，已停止读取该包。");
                    return;
                }
                var relative = entry.Name.Replace('\\', '/');
                var name = Path.GetFileName(relative);
                if (relative.Length > 1024 || relative.Contains(':') || relative.StartsWith('/') ||
                    relative.Split('/').Any(part => part is ".." or ".") || relative.Any(char.IsControl))
                {
                    _warnings.Add("已忽略压缩包中路径异常的文件。");
                    name = "";
                }
                if (entry.Size > MaxMember || entry.Size > MaxExpanded - _expanded ||
                    (entry.Size > SampleSize && entry.CompressedSize > 0 && entry.Size / entry.CompressedSize > 300))
                {
                    _warnings.Add("压缩包的解压体积或压缩比过大，已停止读取该包。");
                    return;
                }
                // 也对非日志项的实际解压字节计费，不能让自动跳过未知长度成员绕开上限。
                bool log = Path.GetExtension(name).ToLowerInvariant() is ".log" or ".txt" &&
                    name is not ("模组列表.txt" or "环境与启动信息.txt" or "管理器诊断.txt" or "启动脚本（已脱敏）.txt");
                if (!ReadStream(zip, log ? name : null)) return;
            }
        }

        private bool ReadStream(Stream stream, string? name)
        {
            int total = 0, saved = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int read = stream.Read(_buffer, 0, _buffer.Length);
                if (read == 0) break;
                total += read;
                _expanded += read;
                if (total > MaxMember || _expanded > MaxExpanded)
                {
                    _warnings.Add("解压超过单项 32 MiB 或总计 64 MiB 的限制，已停止读取该包。");
                    return false;
                }
                if (name == null) continue;
                // 保留含启动环境的开头和含最终异常的结尾，中间内容不会无限占用内存。
                int overflow = saved + read - SampleSize;
                if (overflow > 0)
                {
                    _sample.AsSpan(HeadSize + overflow, saved - HeadSize - overflow).CopyTo(_sample.AsSpan(HeadSize));
                    saved -= overflow;
                }
                _buffer.AsSpan(0, read).CopyTo(_sample.AsSpan(saved));
                saved += read;
            }
            if (name != null) Add(name, saved, total > saved);
            return true;
        }

        private void Add(string name, int size, bool split)
        {
            if (size == 0) return;
            if (size > _remainingBytes)
            {
                _warnings.Add("日志采样总量最多 6 MiB，部分文件已忽略。");
                return;
            }
            _remainingBytes -= size;
            var data = _sample.AsSpan(0, size);
            var text = Decode(data, split);
            if (string.IsNullOrWhiteSpace(text) || text.Contains('\0')) return;
            if (split) _warnings.Add("较长日志仅分析前 128 KiB 与末尾 384 KiB，中间的信息可能缺失。");
            var kind = name.StartsWith("crash-", StringComparison.OrdinalIgnoreCase) ? "崩溃报告" :
                name.StartsWith("hs_err", StringComparison.OrdinalIgnoreCase) ? "JVM 错误报告" :
                name.ToLowerInvariant() is "latest.log" or "latest log.txt" ? "latest.log" :
                name.ToLowerInvariant() is "debug.log" or "debug log.txt" ? "debug.log" :
                name.Contains("游戏崩溃前的输出") || name.Equals("rawoutput.log", StringComparison.OrdinalIgnoreCase) ? "PCL 游戏输出" :
                name.Contains("启动器日志") || name.ToLowerInvariant() is "log1.txt" or "log-ce1.log" ? "启动器日志" : "日志";
            ct.ThrowIfCancellationRequested();
            _documents.Add(new($"{kind} #{_documents.Count + 1}", CrashPrivacy.Redact(text, ct)));
        }
    }

    private static string Decode(ReadOnlySpan<byte> data, bool split)
    {
        if (data.StartsWith(Encoding.Unicode.Preamble)) return Decode(data, split, Encoding.Unicode);
        if (data.StartsWith(Encoding.BigEndianUnicode.Preamble)) return Decode(data, split, Encoding.BigEndianUnicode);
        if (data.StartsWith(Encoding.UTF8.Preamble)) return Decode(data, split, Encoding.UTF8);
        try { return Decode(data, split, StrictUtf8); }
        catch (DecoderFallbackException) { return Decode(data, split, Chinese); }
    }

    private static string Decode(ReadOnlySpan<byte> data, bool split, Encoding encoding)
    {
        if (!split) return encoding.GetString(data).TrimStart('\uFEFF');
        var head = data[..HeadSize];
        var tail = data[HeadSize..];
        // 跳过截断处的半行，避免拼接虚构的异常、泄漏残缺凭据或截断多字节字符。
        var newline = encoding.GetBytes("\n");
        int last = head.LastIndexOf(newline), first = tail.IndexOf(newline);
        return (last < 0 ? "" : encoding.GetString(head[..last]).TrimStart('\uFEFF')) +
            "\n…（日志已截短）…\n" + (first < 0 ? "" : encoding.GetString(tail[(first + newline.Length)..]));
    }
}
