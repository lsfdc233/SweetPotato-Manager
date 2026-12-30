// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using SweetPotatoManager.Services.Diagnostics;

namespace SweetPotatoManager.Services;

public sealed partial class ManagerContext
{
    private CrashReport? _lastCrashReport;
    private string? _reportInstance;

    public CrashReport? LastCrashReport =>
        _reportInstance != null && string.Equals(Path.TrimEndingDirectorySeparator(_reportInstance),
            Path.TrimEndingDirectorySeparator(State.ClientPath), StringComparison.OrdinalIgnoreCase) ? _lastCrashReport : null;
    public bool DiagnosingCrash { get; private set; }
    public event Action? CrashChanged;

    public async Task<CrashReport> ImportCrashAsync(IEnumerable<string> paths, CancellationToken ct)
    {
        var input = await CrashReader.ReadAsync(paths, ct).ConfigureAwait(false);
        return await Task.Run(() => CrashSession.Analyze(input, null, ct), ct).ConfigureAwait(false);
    }

    private async Task<CrashReport> DiagnoseExitAsync(CrashSession capture, int session, int pid,
        int code, DateTimeOffset start, DateTimeOffset end, bool cancelled, bool running, CrashLaunch launch)
    {
        OnUi(() =>
        {
            if (session != _sessionId) return;
            DiagnosingCrash = true;
            CrashChanged?.Invoke();
        });
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await Task.Run(() => capture.FinishAsync(pid, code, start, end, cancelled, running, timeout.Token, launch));
        }
        catch (Exception ex)
        {
            // 诊断失败也要完成进程和代理清理；不要把文件路径或异常原文写回报告。
            return new("未知", [], null, [])
            {
                ExitCode = code, StartedAt = start, Elapsed = end - start,
                NormalExit = running && code == 0 && !cancelled, StoppedByUser = cancelled,
                Summary = ex is OperationCanceledException ? "自动诊断超时。" : "自动诊断未完成。",
                Warnings = ["请在崩溃诊断页单独导入本次日志或崩溃报告。"]
            };
        }
    }
}
