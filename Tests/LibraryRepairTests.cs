// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Diagnostics;
using SweetPotatoManager.Services.Updates;

internal static class LibraryRepairTests
{
    private sealed class Fake(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    private static LaunchPlan Plan(string root, JsonArray libraries)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "SweetPotatoClient.json");
        File.WriteAllText(path, new JsonObject { ["id"] = "Test", ["mainClass"] = "example.Main",
            ["libraries"] = libraries }.ToJsonString());
        return LaunchPlanning.Build(new(root, "SweetPotatoClient", "Test", root, path), "Tester", 2048, null, null, "test");
    }

    // 显式验收命令仅用于另建的隔离实例。只执行预检和下载，不启动游戏。
    public static async Task Fresh(string version, string java)
    {
        var folder = MinecraftLauncher.ResolveMinecraftRoot(version)!;
        var env = new LaunchEnvironment(version, "SweetPotatoClient", "SweetPotatoClient", folder,
            Path.Combine(version, "SweetPotatoClient.json"));
        LaunchPlan Check() => LaunchPlanning.Build(env, "Precheck", 4096, java, null, "precheck");
        var plan = Check();
        Console.WriteLine($"Before: {plan.Diagnostics.BlockingIssues.Length} blocking issues");
        var mc = MinecraftLauncher.GetClientVersion(version)!;
        await NeoForgeRuntime.EnsureAsync(mc, java, (n, step) => Console.WriteLine($"{n}% {step}"), default);
        var missing = plan.Diagnostics.MissingLibraries;
        Console.WriteLine($"Missing {missing.Count} libraries");
        var failed = await LibraryRepair.DownloadAsync(missing, default);
        Console.WriteLine($"Failed libraries: {failed}");
        var objects = await plan.Diagnostics.AssetIndexRepair!.MissingObjectsAsync(default);
        Console.WriteLine($"Missing {objects.Count} assets");
        failed = await LibraryRepair.DownloadAsync(objects, default, progress: n => Console.WriteLine($"Assets {n}"));
        Console.WriteLine($"Failed assets: {failed}");
        var after = Check();
        foreach (var issue in after.Diagnostics.Issues.Take(10)) Console.WriteLine(issue.Message);
        if (!after.Success) throw new IOException("Incomplete launch precheck");
        Console.WriteLine($"OK: {after.Diagnostics.Classpath.Length} classpath, {after.Diagnostics.ModulePath.Length} modules, {after.Diagnostics.AssetsChecked} assets");
    }

    public static async Task Live(string root, string versionJson)
    {
        var libs = JsonNode.Parse(File.ReadAllText(versionJson))!["libraries"]!.AsArray();
        const string name = "com.github.oshi:oshi-core:6.4.10";
        var selected = libs.Single(x => x!["name"]!.ToString() == name)!;
        var plan = Plan(root, new JsonArray(selected.DeepClone()));
        var missing = plan.Diagnostics.MissingLibraries;
        if (missing.Count != 1 || await LibraryRepair.DownloadAsync(missing, default) != 0 ||
            Plan(root, new JsonArray(selected.DeepClone())).Diagnostics.Issues.Any(x => x.Kind.StartsWith("library-")))
            throw new IOException("OSHI preflight/repair failed");
        var index = JsonNode.Parse(File.ReadAllText(versionJson))!["assetIndex"]!;
        var assets = Path.Combine(root, "assets");
        var repair = LibraryRepair.ForIndex(assets, "17", index)!;
        var objects = await repair.MissingObjectsAsync(default);
        var language = JsonNode.Parse(File.ReadAllText(Path.Combine(assets, "indexes", "17.json")))!
            ["objects"]!["minecraft/lang/zh_cn.json"]!["hash"]!.ToString();
        var langFile = objects.Single(file => file.ObjectHash == language);
        if (await LibraryRepair.DownloadAsync([langFile], default) != 0 ||
            (await repair.MissingObjectsAsync(default)).Count != objects.Count - 1)
            throw new IOException("Asset download or incremental verification failed");
        Console.WriteLine($"Verified official index 17 and zh_cn.json, {objects.Count} distinct eligible objects");
        Console.WriteLine("Verified OSHI 6.4.10 download and recheck in isolated root");
    }

    public static async Task Run(string root, Action<bool, string> check)
    {
        var fwq = Path.Combine(root, "FWQ");
        var standalone = Path.Combine(fwq, "SweetPotatoClient");
        var runtime = Path.Combine(fwq, ".minecraft");
        var managed = Path.Combine(runtime, "versions", "SweetPotatoClient");
        check(!MinecraftLauncher.IsManagedVersion(standalone) &&
              MinecraftLauncher.ResolveMinecraftRoot(standalone) == runtime &&
              MinecraftLauncher.IsManagedVersion(managed) && MinecraftLauncher.ResolveMinecraftRoot(managed) == runtime &&
              !MinecraftLauncher.IsManagedVersion(Path.Combine(fwq, "versions", "SweetPotatoClient")),
              "FWQ provisions a separate runtime and only .minecraft/versions is launcher-managed");
        var profile = JsonNode.Parse("""{"arguments":{"game":["--fml.mcVersion","1.21.1","--fml.neoForgeVersion","21.1.264","--fml.neoFormVersion","20240808.144430"]}}""")!.AsObject();
        check(NeoForgeRuntime.Required(profile) && !NeoForgeRuntime.Required(new JsonObject()) &&
            !NeoForgeRuntime.Required(JsonNode.Parse(profile.ToJsonString().Replace("21.1.264", "21.1.265"))!.AsObject()),
            "pinned installer only runs for the supported NeoForge and NeoForm combination");
        var products = NeoForgeRuntime.Outputs;
        check(products.Length == 4 && products.Select(p => p.Relative).Distinct().Count() == 4 &&
            products.Any(p => p.Relative.EndsWith("-srg.jar")) && products.Any(p => p.Relative.EndsWith("-extra.jar")) &&
            products.Any(p => p.Relative.EndsWith("-client.jar")) && products.Any(p => p.Relative.EndsWith("-universal.jar")),
            "NeoForge requires the remapped Minecraft SRG jar as well as extra, client and universal");
        Directory.CreateDirectory(standalone);
        var desc = Path.Combine(standalone, "SweetPotatoClient.json");
        profile["mainClass"] = "cpw.mods.bootstraplauncher.BootstrapLauncher";
        File.WriteAllText(desc, profile.ToJsonString());
        var incomplete = LaunchPlanning.Build(new(standalone, "SweetPotatoClient", "Test", runtime, desc),
            "Tester", 2048, null, null, "test");
        check(!incomplete.Success && incomplete.StartInfo == null &&
            incomplete.Diagnostics.BlockingIssues.Any(i => i.Kind == NeoForgeRuntime.Issue),
            "missing processor outputs block Java even with an empty library list");
        var corrupt = Path.Combine(runtime, "libraries", products[0].Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(corrupt)!);
        File.WriteAllText(corrupt, "keep");
        var blocked = false;
        using var badServer = new HttpClient(new Fake([0]));
        try { await NeoForgeRuntime.RestoreAsync(standalone, runtime, products, (_,_) => { }, default, null, badServer); }
        catch (IOException) { blocked = true; }
        var demo = Path.Combine(standalone, NeoForgeRuntime.Folder, "libraries", "org", "demo.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(demo)!);
        File.WriteAllBytes(demo, [1, 2]);
        var digest = Convert.ToHexString(SHA256.HashData(new byte[] {1,2}));
        var steps = new List<string>();
        await NeoForgeRuntime.RestoreAsync(standalone, runtime, [("org/demo.jar", digest)],
            (_,text) => steps.Add(text), default, null, badServer);
        check(steps[0].EndsWith("0/1") && steps[^1].EndsWith("1/1") &&
            File.ReadAllBytes(Path.Combine(runtime,"libraries","org","demo.jar")).SequenceEqual(new byte[] {1,2}),
            "offline library release validates content and reports exact totals");
        check(blocked && File.ReadAllText(corrupt) == "keep" && NeoForgeRuntime.Missing(runtime) == corrupt,
            "invalid installer outputs cannot replace user files or pass preflight");
        var bytes = "test-content"u8.ToArray();
        var sha1 = Convert.ToHexString(SHA1.HashData(bytes));
        JsonObject Library(string path, string prefix = "https://libraries.minecraft.net/") => new()
        {
            ["name"] = "test:library:1",
            ["downloads"] = new JsonObject { ["artifact"] = new JsonObject {
                ["path"] = path, ["url"] = prefix + path, ["size"] = bytes.Length, ["sha1"] = sha1 } }
        };
        var libs = new JsonArray();
        for (int i = 0; i < 50; i++) libs.Add(Library($"test/{i}.jar"));
        libs.Add(Library("test/neo.jar", "https://maven.neoforged.net/releases/"));
        libs.Add(Library("test/invalid.jar", "https://libraries.minecraft.net.evil/"));
        libs.Add(Library("test/insecure.jar", "http://libraries.minecraft.net/"));
        libs.Add(Library("test/../escape.jar"));
        libs.Add(Library("test/wrong.jar", "https://libraries.minecraft.net/other/"));
        var skipped = Library("test/skipped.jar");
        skipped["rules"] = JsonNode.Parse("""[{"action":"disallow"}]""");
        libs.Add(skipped);
        var plan = Plan(root, libs);
        var missing = plan.Diagnostics.MissingLibraries;
        check(missing.Count == 51, "repair covers more than 40 issues and excludes disallowed rules, paths and sources");
        var dir = Path.Combine(root, "libraries", "test");
        using var wrong = new HttpClient(new Fake(new byte[bytes.Length]));
        using var shortResponse = new HttpClient(new Fake([0]));
        check(await LibraryRepair.DownloadAsync([missing[0]], default, wrong) == 1 &&
              await LibraryRepair.DownloadAsync([missing[0]], default, shortResponse) == 1 &&
              !Directory.EnumerateFiles(dir).Any(), "wrong digest or length never leaves a library or temporary file");
        using var good = new HttpClient(new Fake(bytes));
        File.WriteAllText(Path.Combine(dir, "1.jar"), "keep");
        check(await LibraryRepair.DownloadAsync(missing, default, good) == 0 &&
            Directory.GetFiles(dir).Length == 51 && File.ReadAllText(Path.Combine(dir, "1.jar")) == "keep" &&
            Plan(root, new JsonArray(Library("test/0.jar"))).Diagnostics.MissingLibraries.Count == 0,
            "download rechecks dependencies without overwriting existing files");
        var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { objects = new Dictionary<string, object>
        {
            ["minecraft/lang/test.json"] = new { hash = sha1, size = bytes.Length },
            ["minecraft/lang/alias.json"] = new { hash = sha1, size = bytes.Length },
            ["minecraft/sounds/music/test.ogg"] = new { hash = new string('b', 40), size = 3 },
            ["minecraft/sounds/records/test.ogg"] = new { hash = new string('c', 40), size = 3 }
        } });
        var hash = Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
        var manifest = new JsonObject { ["size"] = data.Length, ["sha1"] = hash,
            ["url"] = $"https://piston-meta.mojang.com/v1/packages/{hash}/17.json" };
        var assets = Path.Combine(root, "assets");
        using var indexClient = new HttpClient(new Fake(data));
        var index = LibraryRepair.ForIndex(assets, "17", manifest)!;
        var objects = await index.MissingObjectsAsync(default, indexClient);
        check(objects.Count == 1 && await LibraryRepair.DownloadAsync(objects, default, good) == 0 &&
            (await index.MissingObjectsAsync(default, wrong)).Count == 0,
            "empty assets tree gets a verified index and deduplicated objects, retains local-only audio and resumes offline");
        manifest["url"] = "https://example.org/index.json";
        check(LibraryRepair.ForIndex(assets, "17", manifest) == null &&
            LibraryRepair.ForIndex(assets, "../17", manifest) == null, "foreign index URLs and traversal rejected");
        File.AppendAllText(Path.Combine(assets, "indexes", "17.json"), " ");
        var rejected = false;
        try { await index.MissingObjectsAsync(default); } catch (IOException) { rejected = true; }
        check(rejected, "unverified local index cannot authorize downloads");
        var signals = new HashSet<string>();
        FailureClassifier.CollectJavaSignals("[游戏错误] java.lang.NoClassDefFoundError: private-name --accessToken secret", signals);
        const string warning = "[main/WARN] [mixin/]: Error loading class: optional (java.lang.ClassNotFoundException: optional)";
        FailureClassifier.CollectJavaSignals(warning, signals);
        check(FailureClassifier.Classify([warning], 1).Code == FailureClassifier.ProcessExit && signals.Count == 1,
            "missing optional mod warning does not explain an unrelated exit");
        var start = DateTimeOffset.Now;
        new LaunchRecord(start, End: start.AddSeconds(1), Code: 1, JavaSignals: signals.ToArray()).Write(root);
        var run = RunHistory.Scan(new UpdateStore(root), default).Runs.Single();
        check(signals.SetEquals(["NoClassDefFoundError"]) && run.Failure?.Code == "java-classpath",
            "early Java stderr contributes only fixed signals to history without latest.log");
        check(FailureClassifier.Classify(["Unrecognized VM option"], 1).Code == "java-option" &&
              FailureClassifier.Classify(["Could not reserve enough space"], 1).Code == "java-native-memory" &&
              FailureClassifier.Classify([], 1).Code == FailureClassifier.ProcessExit,
              "JVM argument and memory errors remain distinct from an unexplained exit");
    }
}
