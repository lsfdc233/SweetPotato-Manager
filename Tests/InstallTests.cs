// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Reflection;
using System.Security.Cryptography;
using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Git;

internal static class InstallTests
{
    public static async Task Run(string root, Action<bool, string> check)
    {
        var field = typeof(ConfigStore).GetField("_configDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = field.GetValue(null);
        field.SetValue(null, Path.Combine(root, "test-config"));
        try
        {
            var target = Path.Combine(root, "SweetPotatoClient");
            var tracker = new InstallTracker(target, (_, _) => { });
            var commit = new string('a', 40);
            tracker.PinCommit(commit);
            tracker.Report(24, "下载 Git 快照");
            tracker.AddTransfer("Git 快照", "https://user:private@example.com/repo/git-upload-pack?secret=abc#bad", 300, TimeSpan.FromSeconds(2));
            tracker.AddTransfer("Git 快照", "https://example.com/repo/git-upload-pack", 600, TimeSpan.FromSeconds(1));
            tracker.Save();
            var saved = InstallState.Load()!;
            var json = File.ReadAllText(InstallState.FileName);
            check(InstallState.IsPending(target) && saved.Progress == 24 && saved.Downloads is
                [{ Bytes: 900, AverageBytesPerSecond: 300, Url: "https://example.com/repo/git-upload-pack" }] &&
                !json.Contains("private") && !json.Contains("secret") && !json.Contains("#bad"),
                "per-step install rates exclude credentials, fragments and queries");
            var data = "test payload"u8.ToArray();
            var first = new GitTreeEntry { Path = "mods/demo.jar", BlobSha = GitObjectStore.ComputeSha(GitObjectType.Blob, data) };
            var second = new GitTreeEntry { Path = "config/nested/options.txt", BlobSha = first.BlobSha };
            new GitInstall(tracker, _ => { }).WriteFile(first, data);
            var resumed = new InstallTracker(target, (_, _) => { });
            var git = new GitInstall(resumed, _ => { });
            check(resumed.State.JobId == saved.JobId && resumed.State.Commit == commit &&
                  git.Pending([first, second], default).SequenceEqual([second]) && !Directory.Exists(target),
                  "reopened installation rechecks staged blobs and resumes only the missing paths");
            bool Blocked(Action action)
            {
                try { action(); return false; }
                catch (Exception e) when (e is IOException or InvalidDataException) { return true; }
            }
            check(Blocked(() => git.WriteFile(second, [0])) && Blocked(() => git.WriteFile(first, data)) &&
                  Blocked(() => git.Pending([new GitTreeEntry { Path = "../outside" }], default)),
                  "reject wrong content, clobbering and paths outside installation staging");
            git.WriteFile(second, data);
            Directory.CreateDirectory(target);
            var keep = Path.Combine(target, "personal.txt");
            File.WriteAllText(keep, "keep");
            check(Blocked(() => git.Publish(commit)) &&
                !await new ClientService().InstallAsync(target, _ => { }, (_, _) => { }) &&
                File.ReadAllText(keep) == "keep" && InstallState.IsPending(target),
                "existing destination stays intact even when it changes before checkout");
            File.Delete(keep);
            git.Publish(commit);
            check(File.Exists(Path.Combine(target, ".sweetpotato", "runtime-pending")) &&
                File.ReadAllBytes(Path.Combine(target, first.Path)).SequenceEqual(data) &&
                File.ReadAllText(Path.Combine(target, "version.txt")) == commit,
                "runtime checkpoint and snapshot appear together");
            var version = Path.Combine(target, "SweetPotatoClient.json");
            check(!MinecraftLauncher.ReadableClient(null) && !MinecraftLauncher.ReadableClient("") &&
                !MinecraftLauncher.ReadableClient(Path.Combine(root, "missing")), "unconfigured and missing clients show installer");
            File.WriteAllText(version, """{"mainClass":"demo"}""");
            File.WriteAllBytes(Path.Combine(target, "SweetPotatoClient.jar"), [1]);
            check(!MinecraftLauncher.ReadableClient(target), "returning to settings during runtime setup shows installer");
            resumed.Save(completed: true);
            check(!MinecraftLauncher.ReadableClient(target) && !new ClientService().Select(target, _ => { }),
                "an incomplete runtime checkpoint cannot be imported even if install history is complete");
            File.Delete(Path.Combine(target, ".sweetpotato", "runtime-pending"));
            check(MinecraftLauncher.ReadableClient(target), "complete readable client opens settings");
            check(InstallPaths.Resolve(root, true) == target && InstallPaths.Resolve(target, false) == target &&
                InstallPaths.Resolve($" \"{target}\" ", true) == target && InstallPaths.Resolve("relative", false) == null,
                "typed, quoted and parent paths select the same client without accepting relative paths");
            File.WriteAllText(version, "{");
            check(!MinecraftLauncher.ReadableClient(target), "broken client returns to installer");
            check(InstallState.Load() is { Progress: 100, CompletedAt: not null } && !InstallState.IsPending(target),
                "a completed installation no longer shows a resume action");
            File.WriteAllText(InstallState.FileName, "{");
            check(InstallState.Load() == null, "malformed install history does not block opening the installer");

            check(!new ClientService().Select(target, _ => { }), "broken client cannot replace configured path");
            var reinstall = new InstallTracker(target, (_, _) => { });
            var swap = new GitInstall(reinstall, _ => { }, reinstall: true);
            swap.WriteFile(first, data);
            File.WriteAllText(keep, "world");
            swap.Publish(commit);
            var old = target + ".backup-" + reinstall.State.JobId.ToString("N");
            check(File.ReadAllText(Path.Combine(old, "personal.txt")) == "world" &&
                File.Exists(Path.Combine(target, first.Path)) && !File.Exists(keep),
                "confirmed reinstall keeps original data in a sibling backup");
            byte[] body = Enumerable.Range(0, 79).Select(i => (byte)i).ToArray();
            var packed = body.Concat(SHA1.HashData(body)).ToArray();
            foreach (int chunk in new[] { 1, 7, 19, 20, 21, 45, 4096 })
            {
                using var stream = new PackChecksumStream(new MemoryStream(packed));
                var buffer = new byte[chunk + 4];
                while (stream.Read(buffer, 2, chunk) != 0) { }
                stream.Verify();
            }
            packed[^1] ^= 1;
            using var corrupt = new PackChecksumStream(new MemoryStream(packed));
            corrupt.CopyTo(Stream.Null);
            check(Blocked(corrupt.Verify), "pack checksum handles split trailers and rejects corrupt data");
        }
        finally { field.SetValue(null, previous); }
    }
}
