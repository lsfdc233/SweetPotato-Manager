// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Diagnostics;

public static partial class CrashAnalyzer
{
    // 新规则只需在表内声明。ID 用于跨日志合并，基础分体现证据特异性，不是统计概率。
    // 所有回调仅接收已脱敏的单行；不得在此进行文件、网络访问或执行外部工具。
    private sealed record Rule(string Id, string Title, int Confidence, Func<string, bool> Matches,
        string[] Solutions, Func<string, IEnumerable<string>>? Suspects = null, Func<string, string?>? Advice = null,
        Func<string, string>? EvidenceKey = null);

    private static readonly Regex MixinError = Pattern(
        @"MixinApplyError|MixinTransformerError|MixinTargetAlreadyLoadedException|InvalidMixinException|InvalidInjectionException|InjectionError|InjectionValidationException|critical injection failure|Mixin apply (?:for mod [\w.-]+ )?failed|Mixin (?:transformation|apply) of .+ failed|Mixin .+ (?:FAILED during|failed injection check)|Mixin 注入失败");
    private static readonly Regex MixinOwner = Pattern(
        @"(?:\bfrom mod\b|\bapply for mod\b|\bprovided by)\s+['""]?(?<id>[\w.-]+)");
    private static readonly Regex MixinFile = Pattern(
        @"(?:^|[^\w.-])(?:mixins?[.-](?<prefix>[\w-]+)(?:\.[\w.-]+)?|(?<suffix>[\w-]+)[.-]mixins?(?:\.[\w.-]+)?)\.json");
    private static readonly Regex ClassVersion = Pattern(@"class (?:file (?:major )?version|file versions up to)\s+(\d{2,3})");
    private static readonly Regex JavaRequirement = Pattern(
        @"(?:requires?|needs?|must use|depends on) (?:a )?(?:newer (?:version of )?)?(?:java\b|jdk\b|jre\b)|java (?:version .+ )?(?:is not supported|incompatible)|requires .+ \(java\)|Java 版本不兼容");
    private static readonly Regex DependencyError = Pattern(
        @"missing (?:or unsupported )?(?:mandatory |required )?(?:dependencies|dependency|mods?)\b|MissingModsException|ModResolutionException|mod .+ (?:requires|depends on) .+|currently,? [\w.-]+ is not installed|(?:actual version:|found:)\s*['""]?\[missing\]|requires .+ (?:which is missing|is not installed)|缺少(?:前置|依赖)|模组依赖缺失");
    private static readonly Regex DependencyOwner = Pattern(
        """(?:\bMod\s+['"][^'"]+['"]\s+\(|\bMod\s+(?:ID\s*[:=]\s*)?['"]?|\bRequested by:\s*['"]?|\bCurrently,?\s+|\b(?:requires|depends on)\s+['"]?|\bModID\s*[:=]\s*['"]?)(?<id>[a-z_][\w.-]*)""");
    private static readonly Regex ParenthesizedId = Pattern("""['"]\s+\((?<id>[a-z_][\w.-]*)\)""");
    private static readonly Regex NativeMemory = Pattern(
        @"insufficient memory for the Java Runtime|native memory allocation .*failed|could not reserve enough space|unable to create (?:new )?native thread|failed to map memory|paging file is too small|页面文件太小");
    private static readonly Regex ModInit = Pattern(
        @"could not execute entrypoint stage|failed to create mod instance|failed to load correctly|failed to (?:construct|initialize) mod|ModLoadingException|ModLoadingIssue|caught exception from ");
    private static readonly Regex EntrypointMod = Pattern(
        """(?:\bprovided by\s+|\bModID\s*[:=]\s*|\bcaught exception from\s+|\bfailed to initialize mod\s+)['"]?(?<id>[a-z_][\w.-]*)""");
    private static readonly Regex ModJar = Pattern("""(?:^|[\s/\\'"])(?<id>[\w.+-]+\.jar)\b""");
    private static readonly Regex MissingPlayer = Pattern(
        """\bNullPointerException\b.*\b(?:minecraft|mc)(?:\.getInstance\(\))?\.player["']?\s+is null\b""");
    private static readonly Regex MissingRuntime = Pattern(
        """\bMod ID:\s*['"]?(?<id>minecraft|neoforge|forge|fabricloader)['"]?\s*,.*Actual version:\s*['"]?\[MISSING\]""");
    private const int AccessViolation = unchecked((int)0xC0000005);

    private static readonly Rule[] Rules =
    [
        new("player-unavailable", "客户端玩家对象尚未就绪或已释放", 90, MissingPlayer.IsMatch,
            ["某段代码在本地玩家不存在时访问了玩家对象。仅凭空指针无法认定责任模组。",
             "留意崩溃发生在进服、切换世界还是断开连接时。在实例副本中核对近期改动的客户端模组，逐项回退验证。"]),
        new("mixin", "Mixin 注入失败", 94, MixinError.IsMatch,
            ["核对注入模组与游戏版本、加载器及目标模组的兼容性。", "在副本中逐个停用改动同一目标的模组，验证冲突来源。"], MixinSuspects),
        new("java-version", "Java 版本或字节码不兼容", 96, line =>
            Has(line, "UnsupportedClassVersionError") || Has(line, "Unsupported class file major version") ||
            Has(line, "compiled by a more recent version") || JavaRequirement.IsMatch(line),
            ["在游戏设置中选择与游戏和模组要求匹配的 Java 可执行文件。", "若当前 Java 已满足要求，请检查加载器及 ASM 是否支持该字节码版本。"],
            Advice: JavaAdvice),
        new("missing-runtime", "Minecraft 或加载器基础组件未加载", 97, MissingRuntime.IsMatch,
            ["请先核对所选实例、Minecraft 版本与加载器版本。在「安装与修复」中补齐运行库，再检查整合包文件完整性。",
             "Requested by 列出依赖这些基础组件的模组。请保留这些模组，不必逐个删除或重装。"],
            EvidenceKey: line => MissingRuntime.Match(line).Groups["id"].Value),
        new("missing-dependency", "缺少必要依赖或依赖版本不匹配", 93,
            line => DependencyError.IsMatch(line) && !JavaRequirement.IsMatch(line) && !MissingRuntime.IsMatch(line),
            ["按日志中 requires、Expected range 指定的版本范围补齐依赖，检查是否被停用。",
             "确认依赖与当前 Minecraft 和加载器匹配，不要同时保留多个版本。"], DependencySuspects),
        new("duplicate-mod", "重复安装模组", 94, line =>
            Has(line, "DuplicateModsFoundException") || Has(line, "Duplicate mods") || Has(line, "duplicate mod id") ||
            Has(line, "Found duplicate mod") || Has(line, "duplicate versions for mod"),
            ["对照重复的模组 ID 与文件名，在副本中仅保留与整合包匹配的版本。"],
            line => Captures(ModJar, line).Concat(DependencySuspects(line))),
        new("native-memory", "系统内存或本机资源不足", 93, NativeMemory.IsMatch,
            ["关闭占用内存的程序，检查系统可用内存与分页文件。", "适当调低游戏最大堆内存，为 JVM 本机内存和线程预留空间。"]),
        new("out-of-memory", "Java 内存不足", 95, line =>
            (Has(line, "OutOfMemoryError") || Has(line, "Java heap space") || Has(line, "GC overhead limit exceeded")
              || Has(line, "Java 堆内存不足")) && !NativeMemory.IsMatch(line),
            ["检查可用内存和游戏内存上限。堆内存不足时可在留足系统内存后适当增加分配。",
             "降低视距、材质分辨率，检查近期新增模组是否持续占用内存。"]),
        new("graphics", "显卡驱动或 OpenGL 初始化失败", 89, line =>
            Has(line, "GLFW error 65542") || Has(line, "GLFW error 65543") ||
            Has(line, "does not appear to support OpenGL") || Has(line, "Pixel format not accelerated") ||
            Has(line, "Failed to create OpenGL context"),
            ["核对当前显卡是否支持游戏要求的 OpenGL 版本。", "更新对应显卡驱动，选择高性能显卡后关闭光影重试。"]),
        new("invalid-archive", "压缩包或 JAR 损坏", 87, line =>
            Has(line, "java.util.zip.ZipException") || Has(line, "zip END header not found") ||
            Has(line, "invalid or corrupt jarfile") || Has(line, "invalid LOC header"),
            ["按证据定位文件，先备份再检查整合包文件完整性。手动安装的模组需重新核对文件。"],
            line => Captures(ModJar, line)),
        new("jvm-options", "JVM 启动参数无效", 92, line =>
            Has(line, "Unrecognized VM option") || Has(line, "Invalid maximum heap size") ||
            Has(line, "Invalid initial heap size") || Has(line, "Unrecognized option: -X"),
            ["在游戏设置中检查内存上下限，暂时移除自定义 JVM 参数后重试。"]),
        new("jvm-crash", "Java 虚拟机本机层崩溃", 88, line =>
            Has(line, "EXCEPTION_ACCESS_VIOLATION") || Has(line, "A fatal error has been detected by the Java Runtime") ||
            Has(line, "SIGSEGV (0x"),
            ["查看 hs_err_pid 日志中的 Problematic frame，定位涉事动态库。", "核对 Java 架构、显卡驱动和本机库，暂时停用叠加层后重试。"]),
        new("disk-full", "磁盘空间不足", 95, line =>
            Has(line, "No space left on device") || Has(line, "not enough space on the disk") || Has(line, "磁盘空间不足"),
            ["检查游戏目录和临时目录所在磁盘的剩余空间，备份存档后释放空间。"]),
        new("mod-init", "模组初始化失败", 78, ModInit.IsMatch,
            ["先排查内层异常，再核对相关模组及其前置的版本。可在整合包副本中回退最近的改动。"],
            line => Captures(EntrypointMod, line)),
        new("native-library", "本机动态库加载失败", 87, line =>
            Has(line, "UnsatisfiedLinkError") || Has(line, "Failed to load native library"),
            ["检查本机库是否缺失或损坏，核对 Java 与系统架构是否匹配。优先通过整合包修复功能补齐依赖。"]),
        new("missing-class", "找不到所需的类或运行库", 74, line =>
            Has(line, "ClassNotFoundException") || Has(line, "NoClassDefFoundError") && !Has(line, "Could not initialize class") ||
            Has(line, "Could not find or load main class") || Has(line, "java.lang.module.FindException"),
            ["根据缺失的类名核对前置和运行库，尝试检查文件完整性。类名本身不足以确定责任模组。"]),
    ];

    private static IEnumerable<string> Captures(Regex regex, string line)
    {
        foreach (Match m in regex.Matches(line))
            yield return m.Groups["id"].Value.TrimEnd('.');
    }

    private static IEnumerable<string> MixinSuspects(string line)
    {
        var owners = Captures(MixinOwner, line).ToArray();
        if (owners.Length > 0) return owners;
        // 文件名前缀只是线索。仅在明确的 Mixin 报错中使用，避免把注入目标误报为责任模组。
        return MixinFile.Matches(line).Select(m => m.Groups["prefix"].Success
            ? m.Groups["prefix"].Value : m.Groups["suffix"].Value);
    }

    private static IEnumerable<string> DependencySuspects(string line)
    {
        var named = Captures(ParenthesizedId, line).ToArray();
        if (named.Length > 1) return named;
        return named.Concat(Captures(DependencyOwner, line))
            .Where(id => id.ToLowerInvariant() is not ("id" or "version" or "a" or "the" or "any" or "mod" or "missing" or "which" or "java"));
    }

    private static string? JavaAdvice(string line)
    {
        if (ClassVersion.Match(line) is not { Success: true } match ||
            !int.TryParse(match.Groups[1].Value, out var major) || major is < 49 or > 99) return null;
        return $"检测到 class 文件主版本 {major}，对应 Java {major - 44}。请核对该模组及加载器要求。";
    }
}
