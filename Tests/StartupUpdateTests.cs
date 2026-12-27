using SweetPotatoManager.Services;

internal static class StartupUpdateTests
{
    internal static async Task Run(string folder, Action<bool, string> check)
    {
        const string version = "v0.4.0-04092";
        foreach (var early in new[] { true, false })
        foreach (var jump in new[] { true, false })
        {
            var welcome = new TaskCompletionSource();
            var release = new TaskCompletionSource<string?>();
            var calls = new List<string>();
            var flow = StartupUpdates.RunAsync(release.Task, welcome.Task,
                tag => { calls.Add(tag); return Task.FromResult(jump); },
                () => calls.Add("manager"), () => { calls.Add("pack"); return Task.CompletedTask; });
            if (early) release.SetResult(version);
            else welcome.SetResult();
            check(!flow.IsCompleted && calls.Count == 0, $"startup waits for both gates early={early} jump={jump}");
            if (early) welcome.SetResult(); else release.SetResult(version);
            await flow;
            check(calls.SequenceEqual([version, jump ? "manager" : "pack"]),
                $"startup selects one update path early={early} jump={jump}");
        }
        var packs = 0;
        await StartupUpdates.RunAsync(Task.FromResult<string?>(null), Task.CompletedTask,
            _ => throw new Exception("unexpected prompt"), () => throw new Exception("unexpected manager page"),
            () => { packs++; return Task.CompletedTask; });
        check(packs == 1, "no manager offer keeps ordinary pack check");

        var path = Path.Combine(folder, "tail.log");
        check(LogTail.Read(path, 5) == ("", false), "missing tools log is empty");
        File.WriteAllText(path, "管理器");
        check(LogTail.Read(path, 5) == ("管理器", false), "short tools log needs no expansion");
        using (var file = File.Open(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            file.Write(new byte[4 * 1024 * 1024]);
            file.Write(System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("日志中文🍠", 20000))));
            file.Flush();
            var tail = LogTail.Read(path, LogTail.Preview);
            var expanded = LogTail.Read(path, LogTail.Expanded);
            check(tail.Truncated && tail.Text.Length == 6000 && expanded.Text.Length == 60000 &&
                expanded.Text.EndsWith(tail.Text) && !expanded.Text.Contains('�'), "bounded UTF-8 log tail while another writer is open");
            check(LogTail.Read(path, 1).Text == "" && LogTail.Read(path, 2).Text == "🍠", "log tail never splits surrogate pairs");
        }
    }
}
