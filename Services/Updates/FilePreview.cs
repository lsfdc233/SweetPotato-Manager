// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Http;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Updates;

// 预览与应用更新隔离。只读本地原件或验证过 Git 对象编号的副本，不提前标记更新完成。
internal static class FilePreview
{
    private static readonly SemaphoreSlim Slots = new(3);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(18) };
    internal static string Extension(string name) => Path.GetExtension(new IconRequest(name, null).EnabledName).ToLowerInvariant();
    internal static bool Image(string ext) => ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico";
    internal static bool Video(string ext) => ext is ".mp4" or ".mkv" or ".webm" or ".avi" or ".wmv" or ".mov" or ".m4v";
    internal static bool Supports(string name)
    {
        var ext = Extension(name);
        return ext == ".jar" || Image(ext) || Video(ext) || new IconRequest(name, null).Kind != null;
    }

    internal static async Task<string?> ResolveAsync(UpdateItem item, bool online, CancellationToken ct)
    {
        var ext = Extension(item.Name);
        if (!Supports(item.Name)) return null;
        if (File.Exists(item.IconPath)) return item.IconPath;
        if (item.Desired is not { } file || !UpdateStore.IsOid(file.Blob)) return null;
        // 运行库和归档安装器均不应为预览而下载。
        if (item.Name.StartsWith("NeoForge-", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(item.Name).Equals("NeoForge-1.21.1-21.1.264.jar", StringComparison.OrdinalIgnoreCase)) return null;

        await Slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ext == ".jar" && item.PreviewRoot != null && !Planner.Mod(item.Name))
            {
                var store = new UpdateStore(item.PreviewRoot);
                static string Stem(string path) => Regex.Replace(Path.GetFileName(path), @"^(?:(?:\[[^\]]+\]|【[^】]+】)\s*)+", "");
                var stem = Stem(item.Name);
                foreach (var mod in store.Enumerate("mods", false))
                {
                    ct.ThrowIfCancellationRequested();
                    if (Stem(Planner.EnabledPath(mod)).Equals(stem, StringComparison.OrdinalIgnoreCase) &&
                        UpdateStore.Hash(store.Resolve(mod)) == file.Blob) return store.Resolve(mod);
                }
            }
            if (!online || !UpdateStore.IsOid(file.Commit) ||
                !AppInfo.ActiveClientRepository.TrimEnd('/').Equals(AppInfo.ClientRepositoryGit, StringComparison.OrdinalIgnoreCase) ||
                file.SourcePath.Split('/').Any(x => x is "." or ".." or "")) return null;
            if (ext != ".jar" && !Image(ext) && !Video(ext)) return null;
            const int limit = 24 * 1024 * 1024;
            if (file.Size > limit) return null;
            var dir = Path.Combine(AppEnvironment.DataRoot, "cache", "previews");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, file.Blob + ext);
            if (File.Exists(target) && UpdateStore.Hash(target) == file.Blob) return target;
            var url = AppInfo.ClientRepositoryApi + "/raw/" +
                string.Join("/", file.SourcePath.Split('/').Select(Uri.EscapeDataString)) + "?ref=" + file.Commit;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(24));
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) return null;
            var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                await using (var output = File.Open(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[65536];
                    int read;
                    while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
                    {
                        if (output.Length + read > limit) return null;
                        await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    }
                }
                if (UpdateStore.Hash(tmp) != file.Blob) return null;
                File.Move(tmp, target, true);
                Trim(dir);
                return target;
            }
            finally { File.Delete(tmp); }
        }
        finally { Slots.Release(); }
    }

    private static void Trim(string dir)
    {
        long size = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles().Where(f => UpdateStore.IsOid(Path.GetFileNameWithoutExtension(f.Name)))
            .OrderByDescending(f => f.LastWriteTimeUtc))
            try
            {
                size += f.Length;
                if (size > 192L * 1024 * 1024) f.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
