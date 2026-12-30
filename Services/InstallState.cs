// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using SweetPotatoManager.Services.Updates;

namespace SweetPotatoManager.Services;

internal sealed record InstallTransfer(string Step, string Url, long Bytes, double Seconds, double AverageBytesPerSecond);

internal sealed record InstallState(string Target, Guid JobId, DateTimeOffset StartedAt)
{
    internal static string FileName => Path.Combine(AppEnvironment.ProfileRoot, "Config", "install.json");
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; init; }
    public string Commit { get; init; } = "";
    public int Progress { get; init; }
    public string Step { get; init; } = "准备安装";
    public InstallTransfer[] Downloads { get; init; } = [];

    internal bool Matches(string target) => string.Equals(Target,
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)), StringComparison.OrdinalIgnoreCase);

    internal static bool IsPending(string target) => !string.IsNullOrWhiteSpace(target) &&
        Load() is { CompletedAt: null } saved && saved.Matches(target);

    internal static InstallState? Load()
    {
        try
        {
            if (!File.Exists(FileName)) return null;
            var saved = UpdateStore.Load<InstallState>(FileName);
            if (saved.JobId == Guid.Empty || string.IsNullOrWhiteSpace(saved.Target) ||
                !Path.IsPathFullyQualified(saved.Target) || !saved.Matches(saved.Target) ||
                saved.Progress is < 0 or > 100 || saved.Downloads == null ||
                saved.Commit is not ("" or { Length: 40 }) || saved.Commit.Length != 0 && !UpdateStore.IsOid(saved.Commit))
                return null;
            return saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                  or ArgumentException or NotSupportedException) { return null; }
    }
}

internal sealed class InstallTracker
{
    private readonly object _sync = new();
    private readonly Action<int, string> _progress;
    private readonly Stopwatch _lastSave = Stopwatch.StartNew();
    private InstallState _state;
    internal InstallState State { get { lock (_sync) return _state; } }

    internal InstallTracker(string target, Action<int, string> progress)
    {
        var saved = InstallState.Load();
        _state = saved is { CompletedAt: null } && saved.Matches(target) ? saved :
            new InstallState(Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)), Guid.NewGuid(), DateTimeOffset.Now);
        _progress = progress;
        Save();
    }

    // 不记录查询串、片段、用户名或密码；同一步骤同一来源的速度按实际传输时间加权。
    internal void AddTransfer(string stage, string url, long bytes, TimeSpan elapsed)
    {
        if (bytes <= 0 || !Uri.TryCreate(url, UriKind.Absolute, out var source) ||
            source.Scheme is not ("http" or "https")) return;
        var safeUrl = source.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        lock (_sync)
        {
            var items = _state.Downloads.ToList();
            int index = items.FindIndex(x => x.Step == stage && x.Url == safeUrl);
            var previous = index < 0 ? null : items[index];
            var total = (previous?.Bytes ?? 0) + bytes;
            var seconds = (previous?.Seconds ?? 0) + Math.Max(elapsed.TotalSeconds, 0.001);
            var transfer = new InstallTransfer(stage, safeUrl, total, seconds, Math.Round(total / seconds, 1));
            if (index < 0) items.Add(transfer);
            else items[index] = transfer;
            _state = _state with { Downloads = items.ToArray() };
        }
    }

    internal void PinCommit(string commit)
    {
        if (!UpdateStore.IsOid(commit)) throw new InvalidDataException("Git 提交编号无效。");
        lock (_sync)
        {
            _state = _state with { Commit = commit };
            Save();
        }
    }

    internal void Report(int percent, string step)
    {
        lock (_sync)
        {
            _state = _state with { Progress = Math.Clamp(percent, 0, 99), Step = step };
            if (_lastSave.ElapsedMilliseconds >= 800) Save();
            _progress(_state.Progress, step);
        }
    }

    internal void Save(bool completed = false)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.Now;
            _state = _state with { UpdatedAt = now };
            if (completed) _state = _state with { Progress = 100, Step = "安装完成", CompletedAt = now };
            UpdateStore.Save(InstallState.FileName, _state);
            _lastSave.Restart();
        }
    }
}
