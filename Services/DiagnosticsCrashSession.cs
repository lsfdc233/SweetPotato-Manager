// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

namespace SweetPotatoManager.Services.Diagnostics;

/// <summary>只关联本次进程生成或追加的本地证据。无需启动器、网络或完整日志副本。</summary>
internal sealed class CrashSession
{
    private sealed record Stamp(long Size, DateTime Write, byte[] End);
    private readonly Dictionary<string, Stamp> _before = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _output = new();
    private readonly string _root;
    private readonly DateTime _started;
    private bool _incomplete;
    private bool _local;

    private CrashSession(string root)
    {
        _root = root;
        _started = DateTime.UtcNow;
    }

    internal static CrashSession Capture(string root)
    {
        var session = new CrashSession(root);
        try { session._local = CrashReader.LocalDirectory(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (!session._local) return session;
        foreach (var log in session.Logs())
        {
            try
            {
                if (!log.Exists || !CrashReader.LocalFile(log.FullName)) continue;
                var size = log.Length;
                session._before[log.FullName] = new(size, log.LastWriteTimeUtc, Sample(log.FullName, size));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { session._incomplete = true; }
        }
        return session;
    }

    private static byte[] Sample(string path, long size)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var result = new byte[Math.Min(size, 256)];
        stream.Position = size - result.Length;
        stream.ReadExactly(result);
        return System.Security.Cryptography.SHA256.HashData(result);
    }

    private IEnumerable<FileInfo> Logs()
    {
        var folder = new DirectoryInfo(Path.Combine(_root, "logs"));
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
        yield return new FileInfo(Path.Combine(folder.FullName, "latest.log"));
        yield return new FileInfo(Path.Combine(folder.FullName, "debug.log"));
    }

    internal void Append(string sanitizedLine)
    {
        lock (_output)
        {
            if (_output.Count == 512) _output.Dequeue();
            _output.Enqueue(sanitizedLine);
        }
    }

    private bool Fresh(FileInfo file, DateTime until) =>
        file.Exists && file.Length > 0 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
        file.LastWriteTimeUtc >= _started && file.LastWriteTimeUtc <= until;

    private List<string> Select(int pid, DateTime until, Dictionary<string, long> offsets, CancellationToken ct)
    {
        var paths = new List<string>();
        try
        {
            var fatal = new FileInfo(Path.Combine(_root, $"hs_err_pid{pid}.log"));
            if (Fresh(fatal, until)) paths.Add(fatal.FullName);
            var dir = new DirectoryInfo(Path.Combine(_root, "crash-reports"));
            if (dir.Exists && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                var reports = new List<FileInfo>();
                foreach (var file in dir.EnumerateFiles("*.txt"))
                {
                    ct.ThrowIfCancellationRequested();
                    if (Fresh(file, until)) reports.Add(file);
                }
                paths.AddRange(reports.OrderByDescending(x => x.LastWriteTimeUtc).Take(4).Select(x => x.FullName));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _incomplete = true; }

        foreach (var file in Logs())
        {
            try
            {
                if (!Fresh(file, until) || !CrashReader.LocalFile(file.FullName)) continue;
                if (_before.TryGetValue(file.FullName, out var old) && file.Length >= old.Size)
                {
                    if (file.Length == old.Size && old.Write == file.LastWriteTimeUtc) continue;
                    // 同名日志可能被轮换或重写。只有原尾部仍在原位时才按追加处理。
                    if (old.End.AsSpan().SequenceEqual(Sample(file.FullName, old.Size)))
                        offsets[file.FullName] = old.Size;
                }
                paths.Add(file.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _incomplete = true; }
        }
        return paths;
    }

    internal async Task<CrashReport> FinishAsync(int pid, int code, DateTimeOffset startedAt, DateTimeOffset end,
        bool cancelled, bool running, CancellationToken ct, CrashLaunch? launch = null)
    {
        var elapsed = end - startedAt;
        if (cancelled)
            return new("未知", [], null, []) { StoppedByUser = true, StartedAt = startedAt, Elapsed = elapsed,
                ExitCode = code, Summary = "本次启动已由玩家取消。" };
        var offsets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var paths = _local ? Select(pid, end.UtcDateTime.AddSeconds(1), offsets, ct) : [];
        if (!_local) _incomplete = true;
        List<CrashDocument>? archive = code != 0 || !running ? [] : null;
        var input = await CrashReader.ReadSessionAsync(paths, offsets, ct, archive).ConfigureAwait(false);
        var docs = input.Documents.ToList();
        string output;
        lock (_output) output = string.Join('\n', _output);
        if (output.Length > 0) docs.Add(new("Java 进程输出", output));
        if (launch != null)
            docs = docs.Select(d => d with { Text = launch.Anonymize(d.Text) }).ToList();
        var report = Analyze(new([.. docs], input.Warnings), code, ct);
        bool normal = running && report.NormalExit;
        report = report with
        {
            StartedAt = startedAt, Elapsed = elapsed, NormalExit = normal,
            Summary = normal ? "游戏已正常退出。" :
                !running && report.NormalExit ? "游戏窗口出现前进程已退出，暂时没有足够的故障证据。" : report.Summary,
            Warnings = _incomplete ? [.. report.Warnings, "部分运行日志不可读，结论可能不完整。"] : report.Warnings
        };
        if (normal || !_local) return report;
        return CrashArchive.Save(_root, report, archive ?? input.Documents.ToList(), output, launch ?? new(null, [], ""), ct);
    }

    internal static CrashReport Analyze(CrashInput input, int? code, CancellationToken ct)
    {
        var report = CrashAnalyzer.Analyze(input.Documents, code, ct);
        return report with { Warnings = [.. input.Warnings.Concat(report.Warnings).Distinct()] };
    }
}
