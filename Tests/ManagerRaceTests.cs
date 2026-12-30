// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using SweetPotatoManager.Services;

internal static class ManagerRaceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);
    private const string Api = AppInfo.ManagerMainReleaseApi;
    private const string Proxy = AppInfo.GhProxyPrefix;

    // Neither request can finish until the other route starts. A sequential fallback fails the test.
    private sealed class Gate
    {
        private readonly TaskCompletionSource _direct = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _proxy = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Both => Task.WhenAll(_direct.Task, _proxy.Task);
        public Task Enter(bool proxy, CancellationToken ct)
        {
            (proxy ? _proxy : _direct).TrySetResult();
            return Both.WaitAsync(ct);
        }
    }

    private sealed class Network(Func<string, bool, CancellationToken, Task<byte[]>> send) : HttpMessageHandler
    {
        public Gate Discovery { get; } = new();
        public Gate Download { get; } = new();
        public ConcurrentQueue<string> Unexpected { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.AbsoluteUri;
            bool proxy = url.StartsWith(Proxy, StringComparison.Ordinal);
            string direct = proxy ? url[Proxy.Length..] : url;
            if (direct == Api) await Discovery.Enter(proxy, ct);
            else if (!direct.StartsWith(AppInfo.ManagerMainRepo + "/releases/download/", StringComparison.Ordinal))
            {
                Unexpected.Enqueue(url);
                throw new HttpRequestException("Unexpected update URL");
            }
            else if (direct.EndsWith(".nupkg", StringComparison.Ordinal)) await Download.Enter(proxy, ct);
            return new HttpResponseMessage { Content = new ByteArrayContent(await send(direct, proxy, ct)) };
        }
    }

    private sealed record Release(string Tag, string File, byte[] Index, byte[] Signature)
    {
        public string Root => AppInfo.ManagerMainRepo + "/releases/download/" + Tag + "/";
        public byte[] Reply(string url, bool proxy)
        {
            if (url == Api)
                return JsonSerializer.SerializeToUtf8Bytes(new
                {
                    tag_name = Tag, draft = false, prerelease = false, body = proxy ? "proxy" : "direct",
                    assets = new[] { new { name = ReleaseService.Index } }
                });
            if (url == Root + ReleaseService.Index) return Index;
            if (url == Root + ReleaseService.Index + ".sig") return Signature;
            throw new HttpRequestException("Unexpected release URL");
        }
    }

    public static async Task Run(string root, RSA key, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        string publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        byte[] content = new byte[900_000]; // Exercise the part after the initial 512 KiB.
        content[^1] = 1;
        Release Signed(int build)
        {
            var tag = $"v0.4.1-{build:D5}";
            var file = $"SPCM-0.4.{build}-win-x64-full.nupkg";
            byte[] index = JsonSerializer.SerializeToUtf8Bytes(new { SpcmTag = tag, Assets = new[] {
                new { PackageId = "SPCM", Version = $"0.4.{build}", Type = "Full", FileName = file,
                    Size = content.Length, SHA256 = Convert.ToHexString(SHA256.HashData(content)), SHA1 = new string('a', 40) } } });
            return new(tag, file, index, key.SignData(index, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        var current = Signed(4165);
        var stale = Signed(4160);
        var forged = current with { Signature = stale.Signature };
        Task<ReleaseService> Discover(HttpClient client, CancellationToken ct = default) =>
            ReleaseService.Discover(false, ct, client, publicKey).WaitAsync(Limit);

        foreach (var fast in new[] { forged, stale })
        {
            var network = new Network(async (url, proxy, ct) =>
            {
                if (!proxy && url == Api) await Task.Delay(100, ct);
                if (!proxy && fast == stale && url.EndsWith(".sig", StringComparison.Ordinal))
                    await Task.Delay(1100, ct);
                return (proxy ? fast : current).Reply(url, proxy);
            });
            using var client = new HttpClient(network);
            var source = await Discover(client);
            check(network.Discovery.Both.IsCompletedSuccessfully && network.Unexpected.IsEmpty &&
                source.Tag == current.Tag && source.ReleaseBody == "direct",
                $"concurrent discovery rejects a faster {(fast == stale ? "stale" : "mis-signed")} proxy feed");
        }

        var failed = new Network((_, _, _) => throw new HttpRequestException("offline"));
        using (var client = new HttpClient(failed))
        {
            try { await Discover(client); check(false, "offline discovery succeeded"); }
            catch (IOException)
            {
                check(failed.Discovery.Both.IsCompletedSuccessfully && failed.Unexpected.IsEmpty,
                    "both discovery routes fail without contacting Forgejo");
            }
        }

        var hanging = new Network(async (_, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return []; });
        using (var client = new HttpClient(hanging))
        using (var cancel = new CancellationTokenSource())
        {
            var discovery = Discover(client, cancel.Token);
            await hanging.Discovery.Both.WaitAsync(Limit);
            cancel.Cancel();
            try { await discovery; check(false, "cancelled discovery succeeded"); }
            catch (OperationCanceledException) { check(hanging.Unexpected.IsEmpty, "discovery propagates caller cancellation"); }
        }

        foreach (var scenario in new[] { "proxy", "retry", "corrupt", "cancel", "cancel-writing" })
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var network = new Network(async (url, proxy, ct) =>
            {
                if (url == Api && !proxy) throw new HttpRequestException("direct API unavailable");
                if (url != current.Root + current.File) return current.Reply(url, proxy);
                if (scenario == "proxy")
                {
                    if (!proxy)
                    {
                        started.TrySetResult();
                        try { await Task.Delay(Timeout.Infinite, ct); }
                        finally { stopped.TrySetResult(); }
                    }
                    await started.Task.WaitAsync(ct);
                    return content;
                }
                if (scenario == "cancel") await Task.Delay(Timeout.Infinite, ct);
                if (!proxy && scenario == "retry")
                {
                    await Task.Delay(100, ct);
                    return content;
                }
                return new byte[content.Length]; // Equal size, wrong final byte.
            });
            using var client = new HttpClient(network);
            var source = await Discover(client);
            check(source.ReleaseBody == "proxy" && source.FullUrl == current.Root + current.File,
                $"proxy discovery retains canonical GitHub download links ({scenario})");
            var path = Path.Combine(root, current.File);
            var progress = new ConcurrentQueue<int>();
            using var cancel = new CancellationTokenSource();
            bool sawTemp = false;
            var download = source.DownloadReleaseEntry(null!, source.Latest, path, percent =>
            {
                progress.Enqueue(percent);
                if (scenario == "cancel-writing" && percent > 0)
                {
                    sawTemp = Directory.EnumerateFiles(root, "*.part").Any();
                    cancel.Cancel();
                }
            }, cancel.Token);
            await network.Download.Both.WaitAsync(Limit);
            if (scenario == "cancel") cancel.Cancel();
            try
            {
                await download.WaitAsync(Limit);
                if (scenario == "proxy") await stopped.Task.WaitAsync(Limit);
                check((scenario is "retry" or "proxy") && File.ReadAllBytes(path).SequenceEqual(content),
                    scenario == "proxy" ? "a fast proxy cancels a hanging direct download" :
                    "a corrupt winner retries the other route and commits verified bytes");
                check(progress.Count > 1 && progress.Last() == 100 && progress.Count(x => x == 100) == 1 &&
                    progress.SequenceEqual(progress.Order()), $"progress is monotonic and reaches 100 only once ({scenario})");
                File.Delete(path);
            }
            catch (IOException) when (scenario == "corrupt") { }
            catch (OperationCanceledException) when (scenario is "cancel" or "cancel-writing")
            {
                check((scenario == "cancel" || sawTemp) && !progress.Contains(100),
                    $"cancellation before verification does not finish a download ({scenario})");
            }
            check(network.Unexpected.IsEmpty && !Directory.EnumerateFileSystemEntries(root).Any(),
                $"download race leaves no partial files and never contacts Forgejo ({scenario})");
        }
    }
}
