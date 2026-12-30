// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Diagnostics;
using System.IO.Compression;
using SweetPotatoManager.Services.Updates;

internal static class CrashIntegrationTests
{
    internal static async Task RunJava(string root, string java, Action<bool, string> check)
    {
        var script = Path.Combine(root, "CrashProbe.java");
        await File.WriteAllTextAsync(script, """
            import java.nio.file.*;
            class CrashProbe {
                public static void main(String[] args) throws Exception {
                    Files.createDirectories(Path.of("logs"));
                    Files.writeString(Path.of("logs", "latest.log"), "Loading Minecraft 1.21.1 with Fabric Loader 0.16.9\n");
                    System.err.println("--accessToken SecretProbe");
                    throw new RuntimeException("launch", new UnsupportedClassVersionError("class file version 65.0"));
                }
            }
            """);
        var capture = CrashSession.Capture(root);
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new(java) { WorkingDirectory = root, UseShellExecute = false,
                RedirectStandardError = true, CreateNoWindow = true, ArgumentList = { script } }
        };
        var ctx = new ManagerContext();
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) ctx.CaptureOutput(e.Data, capture); };
        process.Start();
        try
        {
            process.BeginErrorReadLine();
            await ctx.Observe(process, root, capture).WaitAsync(TimeSpan.FromSeconds(45));
            var report = ctx.LastCrashReport!;
            check(report is { ExitCode: 1, Loader: "Fabric", ExceptionChain.Length: 2 } &&
                report.Findings.FirstOrDefault()?.Id == "java-version" && File.Exists(report.ExportPath),
                "real JVM exit combines stderr and instance log into an automatic diagnosis");
            using var zip = ZipFile.OpenRead(report.ExportPath!);
            using var text = new StreamReader(zip.GetEntry("游戏崩溃前的输出.txt")!.Open());
            var output = text.ReadToEnd();
            check(output.Contains("UnsupportedClassVersionError") && !output.Contains("SecretProbe"),
                "real JVM output redacted before export");
            var copy = await ctx.ImportCrashAsync([report.ExportPath!], default);
            check(copy.RootCause == report.RootCause && copy.ExitCode == 1, "real JVM ZIP round trip");
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    internal static async Task Run(string root, Action<bool, string> check)
    {
        var logs = Directory.CreateDirectory(Path.Combine(root, "logs"));
        var latest = Path.Combine(logs.FullName, "latest.log");
        var reports = Directory.CreateDirectory(Path.Combine(root, "crash-reports"));
        var stale = Path.Combine(reports.FullName, "crash-old.txt");
        const string previous = "java.lang.OutOfMemoryError: Java heap space\n";
        File.WriteAllText(stale, previous);
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-1));
        File.WriteAllText(latest, previous);
        var now = DateTimeOffset.Now;
        var sample = CrashSession.Capture(root);
        await Task.Delay(25);
        File.AppendAllText(latest, "Loading Minecraft 1.21.1 with Fabric Loader 0.16.9\n" +
            "java.lang.RuntimeException: outer\nCaused by: java.lang.UnsupportedClassVersionError: actual class file version 65.0\n");
        File.WriteAllText(Path.Combine(root, "hs_err_pid222.log"), previous);
        var current = await sample.FinishAsync(111, 1, now, DateTimeOffset.Now, false, false, default);
        check(current.Loader == "Fabric" && current.Findings.FirstOrDefault()?.Id == "java-version" &&
            !current.Findings.Any(f => f.Id == "out-of-memory"), "old log prefix, stale report and unrelated JVM dump are ignored");
        check(current.ExceptionChain.Length == 2 && current.RootCause?.Contains("UnsupportedClassVersionError") == true,
            "last cause is distinct from launcher wrapper");
        sample = CrashSession.Capture(root);
        await Task.Delay(25);
        File.WriteAllText(latest, previous);
        var rewritten = await sample.FinishAsync(111, 1, now, DateTimeOffset.Now, false, false, default);
        check(rewritten.Findings.FirstOrDefault()?.Id == "out-of-memory", "replaced latest.log starts at byte zero");

        sample = CrashSession.Capture(root);
        sample.Append("java.lang.OutOfMemoryError: Java heap space");
        var failed = await sample.FinishAsync(111, 1, now, DateTimeOffset.Now, false, true, default);
        check(failed.Sources.Contains("Java 进程输出") && failed.Findings.Any(x => x.Id == "out-of-memory"),
            "Java output is available when crash reports are absent");
        var normal = await CrashSession.Capture(root).FinishAsync(111, 0, now, DateTimeOffset.Now, false, true, default);
        check(normal.NormalExit && normal.Findings.Length == 0, "clean exit never reuses an old report");

        check(normal.ExportPath == null && current.ExportPath != null && current.ExportPath != rewritten.ExportPath,
            "normal exit skips ZIP and repeated failures never overwrite a report");
        check(Planner.Protected("错误报告/test.zip") && Planner.Protected("crash-reports/test.txt"), "reports are not pack updates");
        using (var zip = ZipFile.OpenRead(current.ExportPath!))
        using (var text = new StreamReader(zip.GetEntry("latest.log")!.Open()))
            check(!text.ReadToEnd().Contains("OutOfMemoryError"), "export excludes the previous session's log prefix");

        var mods = Directory.CreateDirectory(Path.Combine(root, "mods"));
        using (var jar = ZipFile.Open(Path.Combine(mods.FullName, "example.jar"), ZipArchiveMode.Create))
        using (var writer = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
            writer.Write("""{"id":"example","version":"1.2.3","name":"Example"}""");
        File.WriteAllText(Path.Combine(mods.FullName, "disabled.jar.disabled"), "invalid jar");
        File.WriteAllText(Path.Combine(root, "SweetPotatoClient.json"),
            """{"id":"SweetPotatoClient","inheritsFrom":"1.21.1","arguments":["PrivateToken"],"libraries":[{"name":"a:b:1.2","url":"https://example.com/PrivateUrl"}]}""");
        var context = new CrashLaunch(new LaunchDiagnostics { Parameters = new LaunchParameters
        {
            MainClass = "example.Main", JvmArgs = ["-Xmx4G", "-Dpath=PrivateValue"],
            GameArgs = ["--width", "800", "--accessToken", "PrivateToken"]
        } }, ["开始启动", "Cookie: PrivateValue"], "PrivateName");
        sample = CrashSession.Capture(root);
        await Task.Delay(25);
        sample.Append("Java 输出 PrivateName\n[CHAT] PrivateMessage");
        File.WriteAllText(latest, string.Concat(Enumerable.Repeat("a normal line\n", 15000)) + "middle marker\n" +
            string.Concat(Enumerable.Repeat("b normal line\n", 32000)) + "PrivateName --accessToken PrivateValue\n");
        File.WriteAllText(Path.Combine(logs.FullName, "debug.log"), @"C:\Users\PrivateName\Game\example.jar");
        File.WriteAllText(Path.Combine(root, "hs_err_pid111.log"), "VM info");
        File.WriteAllText(Path.Combine(reports.FullName, "crash-PrivateName.txt"),
            "---- Minecraft Crash Report ----\njava.lang.OutOfMemoryError: Java heap space");
        var exported = await sample.FinishAsync(111, 1, now, DateTimeOffset.Now, false, true, default, context);
        using (var zip = ZipFile.OpenRead(exported.ExportPath!))
        {
            var entries = zip.Entries.ToDictionary(e => e.FullName, e =>
            {
                using var reader = new StreamReader(e.Open());
                return reader.ReadToEnd();
            });
            check(entries["latest.log"].Contains("middle marker") && entries.ContainsKey("debug.log") &&
                entries.ContainsKey("crash-1.txt") && entries.ContainsKey("hs_err_pid.log") &&
                entries.ContainsKey("管理器启动器日志.txt") && entries.ContainsKey("游戏崩溃前的输出.txt") &&
                entries.ContainsKey("环境与启动信息.txt") && entries["管理器诊断.txt"].Contains("out-of-memory") &&
                entries["启动脚本（已脱敏）.txt"].Contains("-Xmx4G") && entries["SweetPotatoClient.json"].Contains("a:b:1.2"),
                "ZIP includes logs, output, native and MC crashes, launch metadata, analysis and filtered version");
            check(entries["模组列表.txt"].Contains("example.jar\texample\tFabric") &&
                entries["模组列表.txt"].Contains("1.2.3") && entries["模组列表.txt"].Contains("停用\tdisabled.jar.disabled"),
                "mod list includes loader, id, version and disabled or damaged files");
            check(entries.All(x => !x.Key.Contains("Private") && !x.Value.Contains("Private") &&
                Path.GetExtension(x.Key) is ".log" or ".txt" or ".json"), "no unfiltered paths, player, tokens, scripts or binaries in report");
        }
        var reopened = await new ManagerContext().ImportCrashAsync([exported.ExportPath!], default);
        check(reopened.Findings.FirstOrDefault()?.Id == "out-of-memory" && reopened.ExportPath == null && reopened.ExitCode == 1 &&
            !reopened.Sources.Any(s => s.StartsWith("日志 #")), "export can be reimported without treating advice or inventory as evidence");
        var unavailable = Directory.CreateDirectory(Path.Combine(root, "readonly")).FullName;
        File.WriteAllText(Path.Combine(unavailable, "错误报告"), "do not overwrite");
        var blocked = CrashSession.Capture(unavailable);
        blocked.Append(previous);
        var retained = await blocked.FinishAsync(111, 1, now, DateTimeOffset.Now, false, true, default);
        check(retained.ExportPath == null && retained.Findings.Length > 0 && retained.Warnings.Length > 0 &&
            File.ReadAllText(Path.Combine(unavailable, "错误报告")) == "do not overwrite",
            "a blocked report directory preserves both the existing file and analysis");

        var archive = Path.Combine(root, "PrivateName.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("错误报告/游戏崩溃前的输出.log").Open()))
        {
            writer.WriteLine("NeoForge: 21.1.264");
            writer.WriteLine("java.lang.RuntimeException: C:\\Users\\PrivateName\\instance");
            writer.WriteLine("Caused by: java.lang.OutOfMemoryError: Java heap space");
            writer.WriteLine("Authorization: Bearer PrivateToken");
        }
        var ctx = new ManagerContext();
        var imported = await ctx.ImportCrashAsync([archive], default);
        var share = CrashPresentation.Format(imported);
        check(imported.Findings.Any(x => x.Id == "out-of-memory") && share.Contains("置信度") &&
            share.Contains("建议") && share.Contains("依据") && !share.Contains("Private") && ctx.LastCrashReport == null,
            "PCL ZIP to shareable summary does not leak secrets or replace automatic results");
        var missing = await ctx.ImportCrashAsync([Path.Combine(root, "absent.log")], default);
        check(missing.Warnings.Length > 0 && missing.Sources.Length == 0, "missing input is reported without a stack trace");
    }
}
