// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using SweetPotatoManager.Services.Git;

namespace SweetPotatoManager.Services;

public sealed class ClientService
{
    private static InstallTracker? _active;
    internal static InstallState? ActiveInstall => Volatile.Read(ref _active)?.State;

    public ClientSnapshot Snapshot(string? clientPath)
    {
        if (string.IsNullOrWhiteSpace(clientPath) || !Directory.Exists(clientPath))
        {
            return new ClientSnapshot { Path = clientPath ?? "", Loading = false, Error = "没有客户端" };
        }

        try
        {
            var store = new Updates.UpdateStore(clientPath);
            if (store.HasJournal)
            {
                using var lease = store.Lock();
                store.Recover();
            }
            var version = store.ReadApplied();
            var pcl = new PclService(clientPath);
            return new ClientSnapshot
            {
                Path = clientPath,
                Exists = Directory.Exists(clientPath),
                LocalVersion = version,
                PclExists = pcl.Exists,
                PclReadOnly = pcl.IsReadOnly,
            };
        }
        catch (Exception e)
        {
            return new ClientSnapshot { Path = clientPath, Exists = false, Error = e.Message };
        }
    }

    internal static SweetPotatoManifest? PendingRuntime(string target)
    {
        var marker = Path.Combine(target, ".sweetpotato", "runtime-pending");
        if (!File.Exists(marker)) return null;
        var manifest = new ManifestStore(target).Load();
        try
        {
            return manifest != null && Updates.UpdateStore.IsOid(manifest.Commit) &&
                File.ReadAllText(marker) == manifest.Commit && AppEnvironment.ReadVersion(target) == manifest.Commit
                ? manifest : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public async Task<bool> InstallAsync(
        string target,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default, bool reinstall = false)
    {
        InstallTracker? tracker = null;
        try
        {
            target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
            if (new DirectoryInfo(target).LinkTarget != null) throw new IOException("不能安装到链接目录。");
            var store = new ManifestStore(target);
            var marker = new Updates.UpdateStore(target).Resolve(".sweetpotato/runtime-pending", true);
            var manifest = reinstall ? null : PendingRuntime(target);
            if (manifest != null)
            {
                tracker = new InstallTracker(target, progress);
                Volatile.Write(ref _active, tracker);
                tracker.PinCommit(manifest.Commit);
                log("继续上次未完成的运行库安装。");
            }
            else
            {
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() &&
                    !(reinstall && InstallPaths.CanBackUp(target)))
                {
                    log("目标目录不是空目录：" + target);
                    return false;
                }
                tracker = new InstallTracker(target, progress);
                Volatile.Write(ref _active, tracker);
                await Task.Run(() => new GitInstall(tracker, log, reinstall).RunAsync(ct), ct);
                manifest = store.Load() ?? throw new IOException("Git 快照清单未保存。");
                if (manifest.Commit != tracker.State.Commit) throw new IOException("Git 快照版本不一致。");
            }
            tracker.Report(60, "读取整合包版本与 Java 环境");
            tracker.Save();
            var version = await Task.Run(() => MinecraftLauncher.GetClientVersion(target), ct)
                ?? throw new InvalidDataException("整合包版本清单无效。");
            await MinecraftLauncher.InstallRuntimeAsync(version, ConfigStore.Current.GameJavaPath,
                (percent, step) => tracker.Report(60 + percent * 39 / 100, step), ct, tracker);
            tracker.Report(99, "保存客户端路径");
            AppEnvironment.SaveClientPath(target);
            File.Delete(marker);
            tracker.Save(completed: true);
            progress(100, "安装完成");
            log($"客户端安装完成：{target} @ {manifest.Commit}，{manifest.Files.Count} 个文件");
            return true;
        }
        catch (Exception e)
        {
            try { tracker?.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log("未能保存安装进度。"); }
            log("安装失败：" + e.Message);
            if (tracker != null)
                log("解决问题后可在同一目录点击「继续安装」，已校验的内容会复用。");
            return false;
        }
        finally
        {
            if (tracker != null) Interlocked.CompareExchange(ref _active, null, tracker);
        }
    }

    public bool Select(string clientPath, Action<string> log)
    {
        if (!MinecraftLauncher.ReadableClient(clientPath))
        {
            log("该目录不是有效的 SweetPotatoClient 客户端。");
            return false;
        }
        AppEnvironment.SaveClientPath(clientPath);
        log("已选择客户端：" + clientPath);
        return true;
    }
}
