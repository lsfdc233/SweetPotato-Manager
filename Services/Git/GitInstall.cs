// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using SweetPotatoManager.Services.Updates;

namespace SweetPotatoManager.Services.Git;

// 可恢复安装只在目标旁的独立暂存目录中构建快照。Git HTTP 不支持按字节续传，
// 因此以服务端目录树中的 blob 为恢复点，每次恢复都重新检查本地文件。
internal sealed class GitInstall
{
    private readonly string _url;
    private readonly GitSmartHttpClient _client;
    private readonly InstallTracker _tracker;
    private readonly Action<string> _log;
    private readonly UpdateStore _stage;
    private readonly string _target;

    private readonly bool _reinstall;

    internal GitInstall(InstallTracker tracker, Action<string> log, bool reinstall = false)
    {
        _reinstall = reinstall;
        _tracker = tracker;
        _log = log;
        _url = AppInfo.ActiveClientRepository.TrimEnd('/');
        _client = new GitSmartHttpClient(_url);
        _target = tracker.State.Target;
        var parent = Path.GetDirectoryName(_target) ?? throw new IOException("安装位置不能为根目录。");
        var path = Path.Combine(parent, ".spcm-install-" + tracker.State.JobId.ToString("N"));
        if (new DirectoryInfo(path).LinkTarget != null) throw new IOException("暂存目录不能是链接。");
        _stage = new UpdateStore(path);
    }

    private async Task<GitObjectStore> Fetch(string[] ids, bool snapshot, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var step = snapshot && _client.SupportsFilter ? "Git 目录树" : "Git 快照";
        var previous = _tracker.State;
        long current = 0;
        void Received(long bytes, bool flush)
        {
            var elapsed = clock.Elapsed;
            if (bytes <= current || (!flush && elapsed.TotalSeconds < 1)) return;
            _tracker.AddTransfer(step, _url + "/git-upload-pack", bytes - current, elapsed);
            current = bytes;
            clock.Restart();
            if (!flush)
                _tracker.Report(previous.Progress, $"{previous.Step} · 本批已接收 {bytes / 1048576d:F1} MB");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var result = await _client.FetchAsync(ids[0], null, false, snapshot, AppEnvironment.TempRoot,
            filterBlobNone: snapshot && _client.SupportsFilter, ct: timeout.Token, additionalWants: ids[1..],
            received: Received);
        return result.Store;
    }

    internal async Task RunAsync(CancellationToken ct)
    {
        _tracker.Report(1, "连接 Git 仓库");
        await _client.DiscoverAsync(ct);
        var commit = _tracker.State.Commit;
        if (commit.Length == 0)
        {
            commit = (await _client.GetMainRefAsync("main", ct)).Sha;
            _tracker.PinCommit(commit);
        }
        _tracker.Report(3, _client.SupportsFilter ? "下载 Git 目录树" : "下载 Git 浅快照");
        using var snapshot = await Fetch([commit], true, ct);
        if (!snapshot.TryGet(commit, out var head) || head.Type != GitObjectType.Commit)
            throw new MissingGitObjectException(commit);
        var tree = GitCommitParser.ReadTreeSha(head.ReadBytes());
        if (!UpdateStore.IsOid(tree)) throw new InvalidDataException("Git 目录树编号无效。");
        var resolver = new GitTreeResolver(snapshot, _stage.Resolve(".sweetpotato/trees", true));
        var files = resolver.Resolve(tree);
        var pending = Pending(files.Values, ct, files.Count);
        int done = files.Count - pending.Count;
        _log($"Git 快照 {commit} · {files.Count} 个文件，复用 {done} 个已校验文件。");
        void Report() => _tracker.Report(7 + 51 * done / Math.Max(1, files.Count),
            $"安装整合包 {done}/{files.Count}");
        Report();
        foreach (var batch in pending.Chunk(48))
        {
            ct.ThrowIfCancellationRequested();
            var ids = batch.Select(f => f.BlobSha).Distinct().Where(id => !snapshot.Objects.ContainsKey(id)).ToArray();
            using var group = ids.Length == 0 ? null : await Fetch(ids, false, ct);
            foreach (var entry in batch)
            {
                ct.ThrowIfCancellationRequested();
                if (!snapshot.TryGet(entry.BlobSha, out var blob) && (group == null || !group.TryGet(entry.BlobSha, out blob)))
                    throw new MissingGitObjectException(entry.BlobSha);
                if (blob.Type != GitObjectType.Blob || blob.Sha != entry.BlobSha)
                    throw new InvalidDataException("Git 对象校验失败：" + entry.Path);
                WriteFile(entry, blob.ReadBytes());
                done++;
            }
            Report();
        }
        ct.ThrowIfCancellationRequested();
        _tracker.Report(59, "保存 Git 快照");
        var store = new ManifestStore(_stage.Root);
        _stage.Resolve(".sweetpotato/commits", true);
        store.WriteCommit(commit, head.ReadBytes());
        store.Save(new SweetPotatoManifest
        {
            Commit = commit, Tree = tree, Shallow = true,
            Files = files.ToDictionary(x => x.Key, x => new ManifestFile { Blob = x.Value.BlobSha, Mode = x.Value.Mode },
                StringComparer.OrdinalIgnoreCase)
        });
        Publish(commit);
    }

    internal List<GitTreeEntry> Pending(IEnumerable<GitTreeEntry> entries, CancellationToken ct, int total = 0)
    {
        var pending = new List<GitTreeEntry>();
        int count = 0;
        if (total > 0) _tracker.Report(4, $"检查整合包文件 0/{total}");
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.IsSymbolicLink || entry.Path.Split('/')[0].Equals(".git", StringComparison.OrdinalIgnoreCase))
                throw new IOException("不支持安装 Git 链接或元数据：" + entry.Path);
            var file = _stage.Resolve(entry.Path);
            if (!File.Exists(file)) pending.Add(entry);
            else if (UpdateStore.Hash(file) != entry.BlobSha)
                throw new IOException("暂存文件已被修改，已保留，请移走后继续：" + file);
            count++;
            if (total > 0 && (count % 25 == 0 || count == total))
                _tracker.Report(4 + count * 3 / total, $"检查整合包文件 {count}/{total}");
        }
        return pending;
    }

    internal void WriteFile(GitTreeEntry entry, byte[] data)
    {
        var path = _stage.Resolve(entry.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = _stage.Resolve(".sweetpotato/" + Guid.NewGuid().ToString("N") + ".tmp", true);
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        try
        {
            File.WriteAllBytes(temp, data);
            if (UpdateStore.Hash(temp) != entry.BlobSha) throw new InvalidDataException("整合包文件校验失败：" + entry.Path);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    internal void Publish(string commit)
    {
        void Marker(string path)
        {
            if (File.Exists(path))
            {
                if (File.ReadAllText(path).Trim() != commit) throw new IOException("版本标识冲突，已保留：" + path);
                return;
            }
            using var stream = new FileStream(path, FileMode.CreateNew);
            using var writer = new StreamWriter(stream);
            writer.Write(commit);
        }
        Marker(_stage.Resolve("version.txt"));
        Marker(_stage.Resolve(".sweetpotato/runtime-pending", true));
        if (Directory.Exists(_target))
        {
            if (new DirectoryInfo(_target).LinkTarget != null) throw new IOException("不能安装到链接目录。");
            if (_reinstall)
            {
                if (!InstallPaths.CanBackUp(_target)) throw new IOException("原整合包目录已变化，取消重装。");
                var backup = _target + ".backup-" + _tracker.State.JobId.ToString("N");
                Directory.Move(_target, backup);
                try { Directory.Move(_stage.Root, _target); }
                catch
                {
                    if (!Directory.Exists(_target)) Directory.Move(backup, _target);
                    throw;
                }
                _log("已保留原整合包和存档：" + backup);
                return;
            }
            // 只移除空目录；若准备期间有人写入文件，非递归删除会直接失败。
            Directory.Delete(_target, recursive: false);
        }
        Directory.Move(_stage.Root, _target);
    }
}
