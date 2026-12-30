// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using SweetPotatoManager.Services.Diagnostics;

internal static class CrashRuleTests
{
    internal static void Run(Action<bool, string> check)
    {
        static CrashReport Scan(string text, int? code = null) =>
            CrashAnalyzer.Analyze([new("latest.log", text)], code);
        static CrashFinding? Primary(CrashReport r) => r.Findings.FirstOrDefault();

        var mixin = Scan("""
            [13:10:00] [main/INFO] --launchTarget neoforgeclient
            [13:10:01] [main/FATAL] [mixin/]: Mixin apply for mod demo failed demo.mixins.json:Thing
            java.lang.RuntimeException: game init
            Caused by: org.spongepowered.asm.mixin.throwables.MixinApplyError: Mixin [demo.mixins.json:Thing] FAILED during APPLY
                Suppressed: java.io.IOException: secondary
                    Caused by: java.lang.OutOfMemoryError: secondary
            Caused by: org.spongepowered.asm.mixin.injection.throwables.InvalidInjectionException: injection failed
            java.lang.IllegalStateException: shutdown
            """, 1);
        check(mixin.Loader == "NeoForge" && mixin.ExitCode == 1 && mixin.Sources is ["latest.log"] &&
            Primary(mixin) is { Id: "mixin", Confidence: >= 90, Suspects: ["demo"], Evidence.Length: > 0, Solutions.Length: > 0 },
            "NeoForge Mixin aggregates declaration and configuration evidence");
        check(mixin.ExceptionChain.Length == 3 && mixin.RootCause!.Contains("InvalidInjectionException") &&
              mixin.Findings.Length == 1, "suppressed failures and shutdown errors do not replace nested cause");
        check(Primary(Scan("org.spongepowered.asm.mixin.throwables.MixinApplyError: Mixin [mixins.lights.json:World]"))?.Suspects.Contains("lights") == true,
            "Mixin config with leading mixins identifies a suspect");
        check(Primary(Scan("java.lang.ClassNotFoundException: earlier\nCaused by: org.spongepowered.asm.mixin.transformer.throwables.MixinTargetAlreadyLoadedException: config.mixins.json:World from mod lights")) is
            { Id: "mixin", Suspects: ["lights"] }, "already-loaded Mixin target has priority over outer class errors");
        var forge = Scan("""
            Forge: net.minecraftforge:47.3
            Missing or unsupported mandatory dependencies:
                Mod ID: 'cloth_config', Requested by: 'widgets', Expected range: '[4,)', Actual version: '[MISSING]'
            """);
        check(forge.Loader == "Forge" && Primary(forge) is { Id: "missing-dependency" } missing &&
            missing.Suspects.Contains("widgets") && missing.Suspects.Contains("cloth_config"), "Forge missing mandatory dependency and requester");
        var runtime = Scan("Missing or unsupported mandatory dependencies:\n" +
            string.Concat(Enumerable.Range(0, 50).Select(i =>
                $"Mod ID: 'minecraft', Requested by: 'mod{i}', Actual version: '[MISSING]'\n")) +
            "Mod ID: 'neoforge', Requested by: 'extra', Actual version: '[MISSING]'");
        check(runtime.Findings is [{ Id: "missing-runtime", Suspects.Length: 0, Evidence.Length: 2 }] &&
            runtime.Findings[0].Evidence[1].Contains("neoforge"),
            "a missing game runtime groups repeated requests without blaming dependent mods");
        var fabric = Scan("""
            [main/INFO]: Loading Minecraft 1.21 with Fabric Loader 0.16.1
            Incompatible mods found!
             - Mod 'Test' (widget) 1.0 requires version 1.2 or later of mod 'API' (demo-api), which is missing!
            """);
        check(fabric.Loader == "Fabric" && Primary(fabric) is { Id: "missing-dependency", Suspects: ["widget", "demo-api"] },
            "Fabric optional display names resolve to mod IDs");
        check(Primary(Scan("Mod widget requires library 1.2 or above")) is { Id: "missing-dependency", Suspects: ["widget", "library"] },
            "NeoForge dependency identifies both mod ids");
        var java = Scan("""
            java.lang.RuntimeException: mod initialization
            Caused by: java.lang.UnsupportedClassVersionError: compiled by a more recent version (class file version 65.0), recognizes class file versions up to 61.0
            """);
        check(Primary(java) is { Id: "java-version" } unsupported && unsupported.Solutions[0].Contains("Java 21"),
            "class version 65 maps to Java 21");
        check(Scan("Mod 'Demo' (demo) requires version 21 or later of 'JVM' (java), but only version 17 is present!").Findings is [{ Id: "java-version" }],
            "Java prerequisite is not an absent mod");
        var memory = Scan("""
            ---- Minecraft Crash Report ----
            java.lang.OutOfMemoryError: Java heap space
            -- System Details --
            Is Modded: Probably not. Client brand changed to 'vanilla'
            """);
        check(memory.Loader == "原版" && Primary(memory)?.Id == "out-of-memory", "vanilla crash report and exhausted heap");
        check(Scan("java.lang.OutOfMemoryError: unable to create new native thread").Findings is [{ Id: "native-memory" }],
            "native memory exhaustion does not recommend more heap");
        var generic = CrashAnalyzer.Analyze([
            new("debug.log", "java.lang.ClassNotFoundException: optional"),
            new("crash.txt", "---- Minecraft Crash Report ----\njava.lang.NullPointerException: failed\n at TRANSFORMER/renderer@1/app.Draw.render(Draw.java:12)")]);
        check(Primary(generic) is { Id: "mod-frame", Suspects: ["renderer"], Confidence: < 75 } &&
            generic.RootCause!.Contains("NullPointerException"), "primary crash frame overrides unrelated log errors");
        check(Scan("[main/WARN] [mixin/]: Error loading class: optional (java.lang.ClassNotFoundException: optional)\n[CHAT] MixinApplyError").Findings.Length == 0,
            "ignore optional warnings and player chat");
        check(Scan("java.lang.RuntimeException: transient\nCaused by: java.lang.OutOfMemoryError: recovered\nStopping!", 0) is
            { Findings.Length: 0, RootCause: null, NormalExit: true }, "successful exit suppresses recovered errors");
        check(Scan("---- Minecraft Crash Report ----\njava.lang.OutOfMemoryError: Java heap space", 0).Findings.Length == 1,
            "explicit crash banner outweighs a zero exit");
        check(Scan("---- Minecraft Crash Report ----\njava.lang.IllegalStateException: stopped", 0) is
            { NormalExit: false, Findings.Length: 0 }, "unclassified explicit crash report is not a successful exit");
        check(Primary(Scan("Caused by: java.lang.UnsatisfiedLinkError: failed to locate lwjgl"))?.Id == "native-library",
            "JVM native library linkage errors are not reported as out of memory");
        check(Primary(Scan("Failed to create mod instance. ModID: demo, class demo.Example")) is { Id: "mod-init", Suspects: ["demo"] },
            "failed mod construction names the provider");
        check(Primary(Scan("java.util.zip.ZipException: zip END header not found: bad.jar")) is { Id: "invalid-archive", Suspects: ["bad.jar"] },
            "invalid archive identifies a jar");
        check(Primary(Scan("---- Minecraft Crash Report ----\n-- Mod loading issue for: addon --\nFailure message: Missing mandatory dependencies")) is
            { Id: "missing-dependency", Suspects: ["addon"] }, "NeoForge mod loading section provides owner context");
        var unknown = Scan("no useful data", -1);
        check(unknown.Warnings.Length > 0 && unknown.Findings.Length == 0 && unknown.Summary.Contains("不足"),
            "no diagnosis from exit code alone");
        var player = Scan("""
            ---- Minecraft Crash Report ----
            java.lang.NullPointerException: Cannot read field "level" because "this.minecraft.player" is null
                at TRANSFORMER/minecraft@1.21/net.minecraft.client.Game.tick(Game.java:1)
            """);
        check(Primary(player) is { Id: "player-unavailable", Suspects.Length: 0 } &&
            player.RootCause!.Contains("NullPointerException"), "missing local player is an observation, not proof of a mod conflict");
        check(Scan("java.lang.NullPointerException: Cannot read field because \"this.player\" is null").Findings.Length == 0,
            "generic player fields do not imply the local Minecraft player");
        const string old = "[Launch] [100] Minecraft 已退出，返回值：0";
        const string latest = "12:03:45.200 [ModLaunch] [200] Minecraft 已退出，返回值：-1073741819";
        var native = CrashAnalyzer.Analyze([
            new("latest.log", "java.lang.NoSuchFieldException: earlier\njava.lang.ClassNotFoundException: earlier"),
            new("启动器日志 #2", $"{old}\n{latest}\n[ModLaunch] [201] 辅助程序 已退出，返回值：1")]);
        check(native.ExitCode == -1073741819 && native.RootCause == null && native.ExceptionChain.Length == 0 &&
            Primary(native) is { Id: "jvm-crash", Suspects.Length: 0 } access && access.Evidence[0].Contains("0xC0000005"),
            "last PCL Minecraft access violation outranks earlier Java noise without blaming a driver");
        check(CrashAnalyzer.Analyze([new("启动器日志 #1", $"{latest}\n[ModLaunch] [222] Minecraft 已启动")]).ExitCode == null,
            "a subsequent PCL game launch invalidates an earlier process result");
        check(CrashAnalyzer.Analyze([new("PCL 启动器日志.txt", $"[CHAT] {latest}\n[Tool] [2] Minecraft 已退出，返回值：1\n返回值：-1")]).ExitCode == null &&
            Scan(latest).ExitCode == null, "other launch utility, chat and unqualified log messages cannot set an exit code");
        check(CrashAnalyzer.Analyze([new("启动器日志 #1", latest)], 0) is { NormalExit: true, ExitCode: 0 },
            "explicit process exit status overrides launcher history");
        check(CrashAnalyzer.Analyze([new("启动器日志 #1", latest), new("crash.txt", "---- Minecraft Crash Report ----\njava.lang.OutOfMemoryError: Java heap space")]).Findings is [{ Id: "out-of-memory" }],
            "explicit Minecraft crash report retains priority over launcher status");
        var hidden = Scan("§cjava.lang.OutOfMemoryError: user@example.org --access§aToken SECRET");
        check(Primary(hidden) is { } finding && !finding.Evidence[0].Contains("SECRET") &&
            !hidden.RootCause!.Contains("example.org"), "redact before emitting evidence or cause");
        check(Scan("§a\n" + new string('x', 9000) + "\nGLFW error 65542: driver").Findings is [{ Id: "graphics" }],
            "format-only and very long lines do not interrupt scanning");
        var longChain = Scan("java.lang.Exception: outer\n" + string.Concat(Enumerable.Repeat("Caused by: java.lang.RuntimeException: nested\n", 24)) +
            "Caused by: java.lang.OutOfMemoryError: root");
        check(longChain.ExceptionChain.Length <= 20 && longChain.ExceptionChain[0].Contains("outer") && longChain.RootCause!.Contains("root"),
            "bounded exception chain keeps head and root");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { CrashAnalyzer.Analyze([], null, cancelled.Token); check(false, "analysis cancellation"); }
        catch (OperationCanceledException) { check(true, "analysis cancellation"); }
    }
}
