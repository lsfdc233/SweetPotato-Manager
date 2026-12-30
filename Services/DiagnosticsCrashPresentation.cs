// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Text;

namespace SweetPotatoManager.Services.Diagnostics;

public static class CrashPresentation
{
    // 剪贴板不包含原文、启动命令或本机目录。只导出用户在诊断页看到的结论和证据。
    public static string Format(CrashReport report)
    {
        var text = new StringBuilder();
        text.AppendLine($"Minecraft 离线诊断 · {report.Loader}");
        if (report.ExitCode is int code) text.AppendLine($"进程退出码 {code}");
        text.AppendLine(report.Summary);
        if (report.RootCause != null) text.AppendLine("根因 · " + report.RootCause);
        if (report.ExceptionChain.Length > 1)
        {
            text.AppendLine("异常链（外层至根因）");
            foreach (var entry in report.ExceptionChain) text.AppendLine("  " + entry);
        }
        foreach (var finding in report.Findings)
        {
            text.AppendLine().AppendLine($"{finding.Title} · 置信度 {finding.Confidence}% · {finding.Id}");
            if (finding.Suspects.Length > 0) text.AppendLine("嫌疑模组 · " + string.Join("、", finding.Suspects));
            foreach (var evidence in finding.Evidence) text.AppendLine("依据 · " + evidence);
            foreach (var solution in finding.Solutions) text.AppendLine("建议 · " + solution);
        }
        foreach (var warning in report.Warnings) text.AppendLine("提示 · " + warning);
        return CrashPrivacy.Redact(text.ToString());
    }
}
