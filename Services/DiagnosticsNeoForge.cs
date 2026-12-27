using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SweetPotatoManager.Services.Diagnostics;

// 只允许固定的官方安装器。整合包 JSON 不能指定安装命令。
internal static class NeoForgeRuntime
{
    internal const string Version = "21.1.264";
    internal const string Issue = "neoforge-install";
    private const string Installer = "https://maven.neoforged.net/releases/net/neoforged/neoforge/21.1.264/neoforge-21.1.264-installer.jar";
    private const string InstallerHash = "D7C035DD5436A7C524DFBAD6DF191B0EF34179FD3EDFEE9DC99262AF3B80239B";
    private const string ClientHash = "499F6897D1837516680F3114072D8106E11C9ADCD933FE5CF051B551089B0C99";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    // 处理器生成的库并不在合并后 JSON 的 classpath 中。
    internal static readonly (string Relative, string Digest)[] Outputs =
    [
        ("net/neoforged/neoforge/21.1.264/neoforge-21.1.264-client.jar", "022187E63A4D16902D5FA4E9661F325E5051930CE88FC2DC623DC1F99776239F"),
        ("net/neoforged/neoforge/21.1.264/neoforge-21.1.264-universal.jar", "DD8680641AD05F3D796A77829C682EE999E3907E3DAE77074C39EE804DC33411"),
        ("net/minecraft/client/1.21.1-20240808.144430/client-1.21.1-20240808.144430-srg.jar", "A649BD3CE77F122D0F83AE1B37B4B303E662470F928B9BEE5FBC76580805FFD4"),
        ("net/minecraft/client/1.21.1-20240808.144430/client-1.21.1-20240808.144430-extra.jar", "FD02F80F4EEC9DFAA1714CB62595D013CBAC03D52D19DD0623D1922B999C40B7")
    ];

    internal static bool Required(JsonObject json)
    {
        if (json["arguments"] is not JsonObject arguments || arguments["game"] is not JsonArray args) return false;
        string? Arg(string key)
        {
            for (var i = 0; i + 1 < args.Count; i++)
                if (args[i]?.ToString() == key) return args[i + 1]?.ToString();
            return null;
        }
        return Arg("--fml.neoForgeVersion") == Version && Arg("--fml.mcVersion") == "1.21.1"
            && Arg("--fml.neoFormVersion") == "20240808.144430";
    }

    private static bool Matches(string path, string digest)
    {
        if (!File.Exists(path)) return false;
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input)) == digest;
    }

    internal static string? Missing(string root)
    {
        foreach (var entry in Outputs)
        {
            var path = Path.Combine(root, "libraries", entry.Relative);
            try { if (!Matches(path, entry.Digest)) return path; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return path; }
        }
        return null;
    }

    internal static Task EnsureAsync(MinecraftVersion version, string? configuredJava,
        Action<int, string> progress, CancellationToken ct, InstallTracker? tracker = null) => Task.Run(async () =>
    {
        var json = JsonNode.Parse(await File.ReadAllTextAsync(version.JsonPath, ct)) as JsonObject
            ?? throw new InvalidDataException("整合包版本清单无效。");
        if (!Required(json)) return;
        progress(0, "检查 NeoForge " + Version);
        if (Missing(version.Root) == null)
        {
            progress(100, "复用已校验的 NeoForge " + Version);
            return;
        }
        var java = JavaDiagnostics.Detect(version.Directory, version.Root, 21, configuredJava);
        if (java is not { Available: true, MajorVersion: >= 21 })
            throw new IOException("安装 NeoForge 需要 Java 21 或更高版本，请检查游戏设置。");
        var javaExe = Path.Combine(Path.GetDirectoryName(java.Path)!, "java.exe");
        if (!File.Exists(javaExe)) throw new IOException("找不到 Java 控制台程序，请选择完整 Java 运行时。");
        var tmp = Directory.CreateTempSubdirectory("spcm-nf-");
        try
        {
            var stage = tmp.FullName;
            var vanilla = Directory.CreateDirectory(Path.Combine(stage, "versions", "1.21.1")).FullName;
            var game = Path.Combine(vanilla, "1.21.1.jar");
            File.Copy(Path.Combine(version.Directory, "SweetPotatoClient.jar"), game);
            if (!Matches(game, ClientHash)) throw new InvalidDataException("Minecraft 1.21.1 主文件校验失败，请修复整合包。");
            await File.WriteAllTextAsync(Path.Combine(stage, "launcher_profiles.json"), "{\"profiles\":{}}", ct);
            const string fileName = "NeoForge-1.21.1-21.1.264.jar";
            var bundled = Path.Combine(version.Directory, fileName);
            var jar = Path.Combine(stage, "installer.jar");
            if (File.Exists(bundled))
            {
                progress(5, "校验整合包随附的 NeoForge 安装器");
                File.Copy(bundled, jar);
                if (!Matches(jar, InstallerHash))
                    throw new InvalidDataException("整合包中的 NeoForge 安装器校验失败，请从更新中心修复该文件。");
            }
            else
            {
                progress(5, "旧版整合包缺少安装器，正在下载 NeoForge " + Version);
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        var watch = Stopwatch.StartNew();
                        var bytes = await Http.GetByteArrayAsync(Installer, ct);
                        await File.WriteAllBytesAsync(jar, bytes, ct);
                        tracker?.AddTransfer("NeoForge 安装器", Installer, bytes.Length, watch.Elapsed);
                        break;
                    }
                    catch (HttpRequestException) when (attempt < 3) { await Task.Delay(attempt * 1000, ct); }
                }
                if (!Matches(jar, InstallerHash)) throw new InvalidDataException("NeoForge 安装器校验失败，已停止。");
            }
            await RunAsync(javaExe, jar, stage, progress, ct);
            progress(95, "校验 Minecraft 与 NeoForge 补丁");
            Publish(stage, version.Root, ct);
            progress(100, "NeoForge " + Version + " 已就绪");
        }
        finally
        {
            try { tmp.Delete(true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppEnvironment.Log("清理安装暂存目录失败：" + e.Message); }
        }
    }, ct);

    private static async Task RunAsync(string java, string jar, string stage, Action<int, string> progress, CancellationToken ct)
    {
        var start = new ProcessStartInfo(java)
        {
            WorkingDirectory = stage, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true,
            ArgumentList = { "-Djava.awt.headless=true", "-jar", jar, "--install-client", stage }
        };
        using var process = new Process { StartInfo = start };
        int count = 0;
        process.OutputDataReceived += (_, e) =>
        {
            var line = e.Data;
            if (line == null) return;
            if (line.StartsWith("Considering library ") && ++count % 5 == 0)
                progress(Math.Min(46, 12 + count / 3), $"准备 NeoForge 支持库 · 已检查 {count} 项");
            if (!line.StartsWith("Processor: ")) return;
            if (line.Contains("MCP_DATA")) progress(48, "提取 NeoForm 映射");
            else if (line.Contains("DOWNLOAD_MOJMAPS")) progress(52, "下载 Minecraft 官方映射");
            else if (line.Contains("MERGE_MAPPING")) progress(58, "合并版本映射");
            else if (line.Contains("jarsplitter")) progress(65, "拆分 Minecraft 客户端");
            else if (line.Contains("AutoRenamingTool")) progress(74, "重映射 Minecraft 类与方法");
            else if (line.Contains("binarypatcher")) progress(85, "应用 NeoForge 客户端补丁");
        };
        progress(12, "安装 NeoForge 支持库");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        ct.ThrowIfCancellationRequested();
        process.Start();
        process.BeginOutputReadLine();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException("NeoForge 安装超时，请检查网络后重试。");
        }
        await errors;
        if (process.ExitCode != 0)
            throw new IOException($"NeoForge 安装失败（退出码 {process.ExitCode}），请检查 Java、网络与磁盘空间后重试。");
    }

    internal static void Publish(string stage, string root, CancellationToken ct)
    {
        if (Missing(stage) is { } bad) throw new InvalidDataException("NeoForge 产物未通过校验：" + Path.GetFileName(bad));
        foreach (var entry in Outputs)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(root, "libraries", entry.Relative);
            if (Matches(target, entry.Digest)) continue;
            LibraryRepair.CheckDirectories(root, target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(Path.Combine(stage, "libraries", entry.Relative), temp);
                if (!Matches(temp, entry.Digest)) throw new IOException("复制 NeoForge 产物失败。");
                ct.ThrowIfCancellationRequested();
                if (File.Exists(target))
                    File.Replace(temp, target, target + ".spcm-" + Guid.NewGuid().ToString("N") + ".bak");
                else File.Move(temp, target);
            }
            finally { File.Delete(temp); }
        }
        if (Missing(root) != null) throw new IOException("NeoForge 安装后校验失败。");
    }
}
