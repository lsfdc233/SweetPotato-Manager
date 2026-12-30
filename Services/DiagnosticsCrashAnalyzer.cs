// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Diagnostics;

/// <summary>无文件或网络访问。每个输入独立提取异常链，再按证据合并同类发现。</summary>
public static partial class CrashAnalyzer
{
    private static Regex Pattern(string expression) => new(expression,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex Benign = Pattern(@"/(INFO|DEBUG|TRACE|WARN)[\] /]|\[(INFO|DEBUG|TRACE|WARN)\]|\[CHAT\]");
    private static readonly Regex Format = Pattern("§[0-9a-fk-or]|\\x1b\\[[0-9;]*m");
    private static readonly Regex Prefix = Pattern(@"^(?:\[[^\]\r\n]*\]\s*:?\s*)+");
    private static readonly Regex ExceptionLine = Pattern(
        """^(?:(?<cause>Caused by:|原因[:：])\s*|Exception in thread "[^"]+"\s+|Exception message:\s*)?(?<type>(?:[\w$]+\.)*[\w$]*(?:Exception|Error|Throwable))(?::|$|\s+\()""");
    private static readonly Regex ModSection = Pattern(@"^--\s*MOD\s+(?:loading issue for:\s*)?(?<id>[\w.-]+)\s*--");
    private static readonly Regex Inventory = Pattern(@"^(?:Fabric Mods|Mod List|Loaded Mods|Installed Mods|ModLauncher services)\s*:");
    private static readonly Regex Frame = Pattern(@"^at\s+TRANSFORMER/(?<id>[\w.-]+)@[^/\s]+/[\w.$]+\(");
    private static readonly Regex PclProcess = Pattern(
        @"\[(?:ModLaunch|Launch)\]\s+\[(?<pid>[0-9]{1,10})\]\s+(?<body>Minecraft\s.*)$");
    private static readonly Regex PclExit = Pattern(
        @"^Minecraft\s+已退出[，,]\s*返回值[：:]\s*(?<code>-?[0-9]{1,10})\s*$");
    private static readonly Regex LoaderBrand = Pattern(@"(?:client|server) brand changed to ['""]vanilla['""]|is modded:\s*(?:probably not|no\b)|\bvanilla (?:client|server)\b");
    private const int MaxChain = 20;
    private const int MaxSamples = 4;

    private sealed class MatchSet(Rule rule)
    {
        internal Rule Rule { get; } = rule;
        internal List<string> Evidence { get; } = [];
        internal HashSet<string>? DistinctEvidence;
        internal List<string> Suspects { get; } = [];
        internal bool AtRoot;
        internal string? Recommendation;
        internal bool InReport;
        internal int Score => Math.Min(99, Rule.Confidence + (AtRoot ? 4 : 0));
    }

    public static CrashReport Analyze(IEnumerable<CrashDocument> documents, int? exitCode = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ct.ThrowIfCancellationRequested();
        var results = new Dictionary<string, MatchSet>();
        var warnings = new HashSet<string>();
        var sources = new List<string>();
        string[] selected = [];
        (string Id, string Evidence)? selectedFrame = null;
        bool fatal = false, selectedReport = false;
        int? launcherCode = null;
        string? launcherSource = null;
        int bestScore = 0, loaderScore = 0;
        string loader = "未知";
        foreach (var document in documents)
        {
            ct.ThrowIfCancellationRequested();
            var name = Clip(CrashPrivacy.Redact(Format.Replace(document.Name, "")).Replace('\\', '/').Split('/').Last(), 96);
            if (string.IsNullOrWhiteSpace(name)) name = "日志";
            sources.Add(name);
            var launcher = name.StartsWith("启动器日志", StringComparison.Ordinal) ||
                Has(name, "PCL") && Has(name, "启动器日志") || name.ToLowerInvariant() is "log1.txt" or "log-ce1.log";
            string? lastPid = null;
            var chain = new List<string>();
            (string Id, string Evidence)? frame = null;
            string? owner = null;
            int lineNo = 0;
            bool inventory = false, report = false;
            int suppressed = -1;
            void CompleteChain()
            {
                if (chain.Count == 0) return;
                // 优先崩溃报告及包含明确因果关系的异常；独立的后续清理错误不应顶替根因。
                var score = (report ? 100 : 0) + (chain.Count > 1 ? 10 : 0) + chain.Count;
                if (score > bestScore || !report && score == bestScore)
                {
                    selected = chain.ToArray();
                    selectedFrame = frame;
                    selectedReport = report;
                    bestScore = score;
                }
                chain.Clear();
                frame = null;
            }

            using var reader = new StringReader(document.Text);
            while (reader.ReadLine() is { } raw)
            {
                if (++lineNo % 128 == 0) ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (raw.Length > 8192)
                {
                    warnings.Add("已截断过长的日志行，部分信息可能不完整。");
                    raw = raw[..8192];
                }
                // 先去除格式码，防止在敏感字段名间插入颜色码绕过脱敏。
                if (raw.AsSpan().IndexOfAny('§', '\x1b') >= 0) raw = Format.Replace(raw, "");
                var line = raw.Trim();
                if (line.Length < 4 || Has(line, "[CHAT]")) continue;
                if (launcher)
                {
                    // 启动器日志可能记录了多轮启动和无关的工具进程。只使用游戏监视器
                    // 明确写出的本轮退出码，不从启动器自身的堆栈推断游戏根因。
                    const string managerExit = "[SPCM] Minecraft exit ";
                    if (line.StartsWith(managerExit, StringComparison.Ordinal) &&
                        int.TryParse(line.AsSpan(managerExit.Length), out int managerCode))
                    {
                        launcherCode = managerCode;
                        launcherSource = $"{name}:{lineNo}";
                    }
                    if (PclProcess.Match(line) is { Success: true } process)
                    {
                        var pid = process.Groups["pid"].Value;
                        if (lastPid != pid)
                        {
                            lastPid = pid;
                            launcherCode = null;
                            launcherSource = null;
                        }
                        if (PclExit.Match(process.Groups["body"].Value) is { Success: true } exit &&
                            int.TryParse(exit.Groups["code"].Value, out int code))
                        {
                            launcherCode = code;
                            launcherSource = $"{name}:{lineNo}";
                        }
                    }
                    continue;
                }
                if (loaderScore < 10) ObserveLoader(line, ref loader, ref loaderScore);
                if (Benign.IsMatch(line)) continue;
                if (line[0] == '[') line = Prefix.Replace(line, "", 1).TrimStart();
                if (line.Length == 0) continue;
                if (Has(line, "---- Minecraft Crash Report ----"))
                {
                    CompleteChain();
                    fatal = report = true;
                    inventory = false;
                    continue;
                }
                if (Has(raw, "/FATAL]") || Has(raw, "[FATAL]") || Has(line, "Exception in thread ") ||
                    Has(line, "A fatal error has been detected by the Java Runtime") || Has(line, "EXCEPTION_ACCESS_VIOLATION"))
                    fatal = true;
                if (line.StartsWith("--", StringComparison.Ordinal))
                {
                    CompleteChain();
                    inventory = Has(line, "System Details");
                    owner = ModSection.Match(line) is { Success: true } mod ? mod.Groups["id"].Value : null;
                    continue;
                }
                if (report && Inventory.IsMatch(line)) { inventory = true; continue; }
                if (inventory && !raw.Contains("/ERROR", StringComparison.OrdinalIgnoreCase) &&
                    !raw.Contains("/FATAL", StringComparison.OrdinalIgnoreCase)) continue;
                var indent = raw.Length - raw.TrimStart().Length;
                if (line.StartsWith("Suppressed:", StringComparison.OrdinalIgnoreCase)) { suppressed = indent; continue; }
                if (suppressed >= 0 && indent >= suppressed && indent > 0) continue;
                suppressed = -1;
                if (line.StartsWith("at ", StringComparison.Ordinal))
                {
                    if (chain.Count > 0 && frame == null && Frame.Match(line) is { Success: true } match)
                    {
                        var id = match.Groups["id"].Value;
                        if (id.Length <= 96 && id.ToLowerInvariant() is not ("minecraft" or "forge" or "neoforge" or "java.base" or "fabricloader"))
                            frame = (CrashPrivacy.Redact(id), $"{name}:{lineNo} · {Clip(CrashPrivacy.Redact(match.Value.TrimEnd('(')), 240)}");
                    }
                    continue;
                }
                if (line.StartsWith("... ", StringComparison.Ordinal)) continue;
                line = CrashPrivacy.Redact(line);
                if (line.Length == 0) continue;
                var exception = ExceptionLine.Match(line);
                if (exception.Success)
                {
                    if (!exception.Groups["cause"].Success) CompleteChain();
                    frame = null;
                    if (chain.Count == MaxChain)
                    {
                        chain.RemoveAt(1);
                        warnings.Add("异常链较长，已省略部分中间异常。");
                    }
                    chain.Add(Clip(line[exception.Groups["type"].Index..], 400));
                }
                foreach (var rule in Rules)
                {
                    if (!rule.Matches(line)) continue;
                    if (!results.TryGetValue(rule.Id, out var group)) results.Add(rule.Id, group = new(rule));
                    if (report && !group.InReport)
                    {
                        group.InReport = true;
                        group.DistinctEvidence?.Clear();
                        group.Suspects.Clear();
                        group.Evidence.Clear();
                        group.Recommendation = null;
                    }
                    if (!report && group.InReport && (group.Rule.Suspects == null || group.Suspects.Count != 0)) continue;
                    group.Recommendation ??= rule.Advice?.Invoke(line);
                    if (rule.Suspects != null)
                    {
                        foreach (var suspect in rule.Suspects(line).Append(owner))
                        {
                            if (group.Suspects.Count >= 8) break;
                            if (string.IsNullOrWhiteSpace(suspect) || suspect.Length > 96 ||
                                group.Suspects.Contains(suspect, StringComparer.OrdinalIgnoreCase)) continue;
                            group.Suspects.Add(CrashPrivacy.Redact(suspect));
                        }
                    }
                    if (group.Evidence.Count < MaxSamples && (rule.EvidenceKey == null ||
                        (group.DistinctEvidence ??= new(StringComparer.OrdinalIgnoreCase)).Add(rule.EvidenceKey(line))))
                        group.Evidence.Add($"{name}:{lineNo} · {Clip(line, 320)}");
                }
            }
            CompleteChain();
        }

        ct.ThrowIfCancellationRequested();
        if (exitCode == null) exitCode = launcherCode;
        else launcherSource = null;
        if (exitCode == AccessViolation && !selectedReport)
        {
            // Windows 异常状态只表明发生了本机内存访问冲突，无法定位驱动或模组。
            // 早期加载阶段已恢复的 Java 异常不能用作本机崩溃的因果链。
            var evidence = $"{launcherSource ?? "Java 进程"} · 退出码 {exitCode} (0xC0000005)";
            var clues = results.TryGetValue("jvm-crash", out var native) ? native.Evidence.Take(MaxSamples - 1) : [];
            var finding = new CrashFinding("jvm-crash", "本机内存访问冲突", 88, [],
                [evidence, .. clues],
                ["优先查看同一进程的 hs_err_pid 日志与 Problematic frame，确认出错模块。",
                 "若没有本机崩溃报告，检查 Java 架构、显卡驱动与本机库，暂时停用叠加层后复现。"]);
            warnings.Add("仅凭退出码无法确认具体的驱动或模组，未将较早的 Java 异常当作本次根因。");
            return new CrashReport(loader, [], null, [finding])
            {
                Warnings = [.. warnings], Summary = finding.Title, Sources = [.. sources], ExitCode = exitCode
            };
        }
        if (exitCode == 0 && !fatal)
        {
            selected = [];
            selectedFrame = null;
            results.Clear();
        }
        var root = selected.LastOrDefault();
        // 加载器的通用“缺少前置”标题常跟着几百行同一运行库的缺失记录。
        // 若没有其他具体依赖，直接显示基础组件诊断，避免重复的模组安装建议。
        if (results.TryGetValue("missing-runtime", out var runtime) && (!selectedReport || runtime.InReport) &&
            results.TryGetValue("missing-dependency", out var dependency) && dependency.Suspects.Count == 0)
            results.Remove("missing-dependency");
        foreach (var group in results.Values)
            group.AtRoot = root != null && group.Rule.Matches(root);
        var findings = results.Values.Where(x => !selectedReport || x.InReport || x.AtRoot)
            .OrderByDescending(x => x.AtRoot).ThenByDescending(x => x.Score)
            .Select(x => new CrashFinding(x.Rule.Id, x.Rule.Title, x.Score, [.. x.Suspects], [.. x.Evidence],
                x.Recommendation == null ? x.Rule.Solutions.ToArray() : [x.Recommendation, .. x.Rule.Solutions]))
            .ToList();
        if (selectedFrame is { } modFrame && findings.Count == 0 && (selectedReport || fatal || exitCode != null))
        {
            findings.Add(new("mod-frame", "根异常涉及模组调用", 62, [modFrame.Id], [modFrame.Evidence],
                ["模组出现在根异常的调用栈，不能据此认定责任。请先备份存档，在副本中核对该模组与其他组件的版本，尝试回退最近的改动。"]));
        }
        if (findings.Count == 0 && exitCode is not (null or 0))
            warnings.Add($"进程退出码 {exitCode}，未找到足以确定故障类型的日志证据。");
        var summary = findings.Count > 0 ? findings[0].Title :
            exitCode == 0 && !fatal ? "游戏正常退出" :
            root != null ? "已提取异常链，故障原因尚不明确" : "当前证据不足，无法确定故障原因";
        return new CrashReport(loader, selected, root, [.. findings])
        {
            Warnings = [.. warnings], Summary = summary, Sources = [.. sources], ExitCode = exitCode,
            NormalExit = exitCode == 0 && !fatal
        };
    }

    private static string Clip(string value, int limit)
    {
        if (value.Length <= limit) return value;
        var end = limit - 1;
        if (char.IsHighSurrogate(value[end - 1])) end--;
        return value[..end] + "…";
    }
    private static bool Has(string text, string token) => text.Contains(token, StringComparison.OrdinalIgnoreCase);

    private static void ObserveLoader(string line, ref string loader, ref int score)
    {
        // Connector 可同时出现 NeoForge 和 Fabric 的类名，优先信任启动器和加载器的明确版本行。
        if (score == 10) return;
        (int strength, string name) = line switch
        {
            _ when Has(line, "neoforgeclient") || Has(line, "neoforgeserver") || Has(line, "NeoForge:") ||
                   Has(line, "NeoForge version") || Has(line, "NeoForge ") && Has(line, "(neoforge)") => (10, "NeoForge"),
            _ when Has(line, "with Fabric Loader") || Has(line, "Fabric Loader:") => (9, "Fabric"),
            _ when Has(line, "forgeclient") || Has(line, "forgeserver") || Has(line, "Forge: net.minecraftforge") || Has(line, "Forge mod loading") => (9, "Forge"),
            _ when Has(line, "net.neoforged.") || Has(line, "neoforge-") || Has(line, "NeoForge ") => (8, "NeoForge"),
            _ when Has(line, "net.minecraftforge.") || Has(line, "Minecraft Forge") || Has(line, "Forge: ") => (7, "Forge"),
            _ when Has(line, "net.fabricmc.loader.") || Has(line, "Fabric Loader") || Has(line, "fabricloader:") || Has(line, "fabric-loader-") => (6, "Fabric"),
            _ when score == 0 && LoaderBrand.IsMatch(line) => (5, "原版"),
            _ => (0, "未知")
        };
        if (strength > score) (score, loader) = (strength, name);
    }
}
