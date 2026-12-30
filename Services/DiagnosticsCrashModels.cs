// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

namespace SweetPotatoManager.Services.Diagnostics;

public sealed record CrashDocument(string Name, string Text);
public sealed record CrashFinding(string Id, string Title, int Confidence, string[] Suspects, string[] Evidence, string[] Solutions);
public sealed record CrashReport(string Loader, string[] ExceptionChain, string? RootCause, CrashFinding[] Findings)
{
    public string? ExportPath { get; init; }
    public string[] Sources { get; init; } = [];
    public string Summary { get; init; } = "";
    public DateTimeOffset? StartedAt { get; init; }
    public TimeSpan? Elapsed { get; init; }
    public bool NormalExit { get; init; }
    public bool StoppedByUser { get; init; }
    public int? ExitCode { get; init; }
    public string[] Warnings { get; init; } = [];
}
