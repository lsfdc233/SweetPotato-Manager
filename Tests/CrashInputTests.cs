// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Text;
using SweetPotatoManager.Services.Diagnostics;

internal static class CrashInputTests
{
    internal static async Task Run(string folder, Action<bool, string> check)
    {
        Directory.CreateDirectory(folder);
        var sample = Path.Combine(folder, "SecretUser.log");
        const string reason = "Caused by: java.lang.OutOfMemoryError: Java heap space";
        const string privateText = "Setting user: SecretUser\n--accessToken SecretUser\n玩家用户名：SecretUser";
        static string Text(CrashInput input) => string.Join("\n", input.Documents.Select(d => d.Name + "\n" + d.Text).Concat(input.Warnings));
        var gbk = CodePagesEncodingProvider.Instance.GetEncoding(936)!;
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, gbk })
        {
            File.WriteAllText(sample, $"中文日志\n{reason}\n{privateText}", encoding);
            var input = await CrashReader.ReadAsync([sample]);
            var text = Text(input);
            check(input.Documents.Length == 1 && text.Contains(reason) && text.Contains("中文日志") &&
                !text.Contains("SecretUser") && File.ReadAllText(sample, encoding).EndsWith(privateText),
                "crash text preserves original file and redacts copy " + encoding.WebName);
        }

        File.WriteAllText(sample, "上次启动 java.lang.StackOverflowError\n");
        var offset = new FileInfo(sample).Length;
        File.AppendAllText(sample, reason + "\n");
        var offsets = new Dictionary<string,long> { [Path.GetFullPath(sample)] = offset };
        var delta = await CrashReader.ReadSessionAsync([sample], offsets, default);
        check(delta.Documents is [{ Text: reason }], "session input reads only bytes written since launch");
        offsets[Path.GetFullPath(sample)] = new FileInfo(sample).Length;
        check((await CrashReader.ReadSessionAsync([sample], offsets, default)).Documents.Length == 0,
            "unchanged session input excludes stale exceptions");

        var archive = Path.Combine(folder, "SecretUser.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            void Entry(string name, string body)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(body);
            }
            Entry("Report/游戏崩溃前的输出.log", "Minecraft 1.21.1\n" + privateText);
            Entry("Report/PCL CE 启动器日志.log", "NeoForge 21.1.264");
            Entry(@"Report\crash-2026-client.txt", reason);
            Entry("Report/启动脚本.bat", "NEVER_IMPORT");
            Entry("Report/模组列表.txt", "NEVER_IMPORT");
            Entry("Report/环境与启动信息.txt", "NEVER_IMPORT");
            Entry("Report/other.zip", "NEVER_IMPORT");
            Entry("../escape.log", "NEVER_IMPORT");
            Entry("C:/private/private.txt", "NEVER_IMPORT");
        }
        var report = await CrashReader.ReadAsync([archive]);
        var summary = Text(report);
        check(report.Documents.Length == 3 && summary.Contains("PCL 游戏输出") && summary.Contains("启动器日志") &&
            summary.Contains("NeoForge 21.1.264") && summary.Contains(reason) && !summary.Contains("SecretUser") &&
            !summary.Contains("NEVER_IMPORT") && report.Warnings.Length > 0,
            "PCL ZIP keeps Chinese game, launcher and crash entries only, rejecting traversal and scripts");

        var gzFile = Path.Combine(folder, "latest.log.gz");
        var longLog = "NeoForge 21.1.264\n" + new string('中', 300000) + "\n" + reason;
        using (var gzip = new GZipStream(File.Create(gzFile), CompressionMode.Compress))
            gzip.Write(Encoding.UTF8.GetBytes(longLog));
        File.WriteAllText(sample, longLog);
        foreach (var file in new[] { sample, gzFile })
        {
            var input = await CrashReader.ReadAsync([file]);
            var text = Text(input);
            check(input.Documents.Length == 1 && input.Warnings.Length > 0 && text.Contains(reason) &&
                text.Contains("NeoForge 21.1.264") && !text.Contains('�'), "head and tail sampling " + Path.GetExtension(file));
        }

        File.WriteAllBytes(archive, [80, 75, 3, 4, 5, 6]);
        var broken = await CrashReader.ReadAsync([archive, sample]);
        check(broken.Documents.Length == 1 && broken.Warnings.Length > 0 && !Text(broken).Contains("SecretUser"),
            "broken ZIP does not expose the local path or discard other logs");
        File.Delete(archive);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        using (var stream = zip.CreateEntry("huge.log").Open()) stream.Write(new byte[2 << 20]);
        var excessive = await CrashReader.ReadAsync([archive]);
        check(excessive.Documents.Length == 0 && excessive.Warnings.Any(s => s.Contains("压缩比")),
            "high-ratio ZIP stops before decompression");
        var limit = await CrashReader.ReadAsync(Enumerable.Repeat(gzFile, 20));
        check(limit.Documents.Length <= 12 && limit.Warnings.Any(w => w.Contains("上限")), "bounded total crash sample");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await CrashReader.ReadAsync([archive], cancelled.Token); check(false, "cancelled report read"); }
        catch (OperationCanceledException) { check(true, "cancelled report read"); }

        var raw = """
            [CHAT] <SecretUser> hello
            [main/INFO] Setting user: SecretUser
            玩家身份：离线 · SecretUser
            [Launch] 玩家用户名：SecretUser
            --username SecretUser --uuid SecretUser
            {"refresh_token":"SecretUser"}
            {"username":"SecretUser Private"}
            ERROR §aaccess§cToken=SecretUser
            Authorization: Bearer SecretUser
            Cookie: abc=SecretUser
            -Dauthlibinjector.yggdrasil.prefetched=SecretUser
            java_command: SecretUser
            COMPUTERNAME=SecretUser
            SOME_THIRD_PARTY_KEY=SecretUser
            Contact: SecretUser@example.com
            https://SecretUser.test/login?token=SecretUser
            Connecting to SecretUser.local, 25565
            --server SecretUser.local
            [SecretUser] /login SecretUser
            C:\Users\SecretUser\mods\example.jar
            /home/SecretUser/.minecraft/mods/example.jar
            D:\SecretUser\Games\mods\example.jar
            127.0.0.1:25565 [2001:db8::3289] fe80::abc%5
            12345678-1234-1234-1234-1234567890ab 123456781234123412341234567890ab
            """;
        var safe = CrashPrivacy.Redact(raw);
        check(!new[] { "SecretUser", "127.0.0.1", "2001:db8", "fe80::", "12345678" }.Any(safe.Contains)
            && safe.Contains("example.jar"), "diagnostics mask credentials, paths, player names, addresses, chat, IDs");
        const string diagnostic = "[12:34:56] [Server thread/ERROR] Mixin org.foo.Class::method failed on NeoForge 21.1.264 Forge 47.2.0 Fabric 0.16.10";
        check(CrashPrivacy.Redact(diagnostic) == diagnostic && CrashPrivacy.Redact(reason) == reason,
            "redaction preserves timestamps, method references, exceptions and loader versions");
    }
}
