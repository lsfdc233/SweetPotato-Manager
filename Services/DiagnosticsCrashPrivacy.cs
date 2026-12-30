// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services.Diagnostics;

/// <summary>对导入、自动诊断和剪贴板采用相同的逐行过滤。超长行或匹配超时不返回原文。</summary>
public static class CrashPrivacy
{
    private static Regex Pattern(string pattern) => new(pattern,
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex Hidden = Pattern(
        @"\[chat\]|^\s*(?:[A-Z_][A-Z_0-9]*=|jvm_args:|java_command:|java_class_path|Launcher Type:)|authlibinjector\.yggdrasil\.prefetched|command[ _]line:|(?:launch|game|jvm) arguments:|hskey-\w+-|(?:^|\s)/(?:login|register|l|msg|tell)\s|\bBearer\s|(?:环境变量|启动参数|启动命令|玩家身份|玩家档案|玩家用户名|验证服务器|启动器标识)\s*[:：]|(?:GameProfile|PlayerProfile)[@{\[]|(?:LocalPlayer|ServerPlayer)\[|(?:joined|left) the game|logged in with entity id");
    private static readonly Regex Credential = Pattern(
        @"(?:\b|--)(?:authorization|(?:set-)?cookie|api[_-]?key|private[_-]?key|(?:client[_-]?)?secret|passwd|password|passwordhash|session(?:id)?|(?:access|refresh|client|id|auth|bearer|security)?[_-]?token|auth[_-]?(?:key|id)|userproperties|xuid|clientid|auth|passphrase|credentials|密码|令牌|密钥)\\?[""']?(?:\s+|[=:：,])");
    private static readonly Regex Account = Pattern(
        """(?:\b(?:setting user|username|playername|logged in as|connecting to|uuid of player|user\.name|server address|hostname|computername)|玩家名|用户名|登录账号|服务器地址|--(?:username|server|uuid)|\b(?:server|player|user|uuid)(?=["']?\s*[:=：]))["']?(?:\s*[:=：,]\s*|\s+)(?:"[^"]*"|'[^']*'|[\w.@:\-\[\]]+)""");
    private static readonly Regex Url = Pattern(@"\b(?:https?|wss?|ftp|file)://[^\s<>""']+");
    private static readonly Regex LocalPath = Pattern(
        """(?:\b[a-z]:[\\/]+|\\\\|\[用户目录\][\\/]+|/(?:home|users|mnt|root|private|var|tmp|opt|srv)/)(?:[^\\/<>:"'|?*\r\n,;]+[\\/]+)+""");
    private static readonly Regex UserDir = Pattern(
        """(?:\b[a-z]:[\\/]+(?:users|documents and settings)|[\\/]+(?:home|users))[\\/]+[^\\/\r\n"<>]+""");
    private static readonly Regex Identifier = Pattern(
        @"(?<![\w.])[\w.+\-]+@[\w.\-]+\.[a-z]{2,}\b|(?<![0-9a-f])(?:[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}|[0-9a-f]{32,})(?![0-9a-f])|\beyJ[\w-]{6,}\.[\w-]+\.[\w-]+|\b(?:github_pat_|gh[pousr]_)[\w-]+");
    private static readonly Regex Address = Pattern(
        @"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?![\w.])|(?<![\w:])(?:[a-f0-9]{0,4}:){2,7}[a-f0-9]{0,4}(?:%\d+)?(?![\w:])");
    private static readonly Regex Format = Pattern(@"\x1b\[[0-9;]*[a-z]|§[0-9a-fk-or]|\p{Cf}");

    public static string Redact(string text) => Redact(text, default);

    internal static string Redact(string text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (!text.Contains('\n') && !text.Contains('\r')) return Line(text);
        using var reader = new StringReader(text);
        var result = new StringBuilder(text.Length);
        while (reader.ReadLine() is { } line)
        {
            ct.ThrowIfCancellationRequested();
            result.AppendLine(Line(line));
        }
        return result.ToString().TrimEnd('\r', '\n');
    }

    private static string Line(string line)
    {
        if (line.Length == 0) return "";
        if (line.Length > 32768) return "[过长行已隐藏]";
        try
        {
            line = Format.Replace(line, "");
            if (Hidden.IsMatch(line)) return "[敏感行已隐藏]";
            // 参数可能含有空格或嵌套 JSON，保留键前的错误线索，舍弃后续值。
            var secret = Credential.Match(line);
            if (secret.Success) line = line[..secret.Index] + "[敏感参数已隐藏]";
            line = Url.Replace(line, "[链接]");
            // 保留 JAR 和类文件名，隐藏其父目录。
            if (line.AsSpan().IndexOfAny('/', '\\') >= 0)
            {
                line = UserDir.Replace(line, "[用户目录]");
                line = LocalPath.Replace(line, "[目录]/");
            }
            line = Account.Replace(line, "[身份信息]");
            line = Identifier.Replace(line, "[已隐藏]");
            // 地址候选还可能是 12:34:56 或 Java 方法引用，不能只按冒号个数判断。
            return Address.Replace(line, m =>
            {
                var candidate = m.ValueSpan;
                if (candidate.Contains(':') && candidate.IndexOf("::") < 0 && candidate.Count(':') != 7)
                    return m.Value;
                return IPAddress.TryParse(candidate, out _) ? "[地址]" : m.Value;
            });
        }
        catch (RegexMatchTimeoutException) { return "[敏感行已隐藏]"; }
    }
}
