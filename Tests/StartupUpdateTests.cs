// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Markdig.Extensions.Alerts;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SweetPotatoManager.Services;

internal static class StartupUpdateTests
{
    internal static async Task Run(string folder, Action<bool, string> check)
    {
        const string version = "v0.4.1-04128";
        foreach (var early in new[] { true, false })
        foreach (var updating in new[] { true, false })
        {
            var welcome = new TaskCompletionSource();
            var release = new TaskCompletionSource<string?>();
            var closed = new TaskCompletionSource<bool>();
            var calls = new List<string>();
            var flow = StartupUpdates.RunAsync(release.Task, welcome.Task,
                tag => { calls.Add(tag); return closed.Task; },
                () => { calls.Add("pack"); return Task.CompletedTask; });
            if (early) release.SetResult(version);
            else welcome.SetResult();
            check(!flow.IsCompleted && calls.Count == 0, $"startup waits for check and welcome early={early}");
            if (early) welcome.SetResult(); else release.SetResult(version);
            check(!flow.IsCompleted && calls.SequenceEqual([version]), "release window opens once and defers pack check");
            closed.SetResult(updating);
            await flow;
            check(updating ? calls.SequenceEqual([version]) : calls.SequenceEqual([version, "pack"]),
                $"only deferring the release window resumes startup pack check updating={updating}");
        }
        var packs = 0;
        await StartupUpdates.RunAsync(Task.FromResult<string?>(null), Task.CompletedTask,
            _ => throw new Exception("unexpected prompt"),
            () => { packs++; return Task.CompletedTask; });
        check(packs == 1, "no manager offer keeps ordinary pack check");

        check(!StartupUpdates.ShouldOffer(true, version, version) && StartupUpdates.ShouldOffer(false, version, version) &&
            StartupUpdates.ShouldOffer(true, "v0.4.1-04129", version), "ignored version does not suppress manual and future offers");
        check(!ManagerReleaseNotes.ShouldInstall(null, true, true, version) &&
            !ManagerReleaseNotes.ShouldInstall(version, false, true, version) &&
            !ManagerReleaseNotes.ShouldInstall(version, true, false, version) &&
            !ManagerReleaseNotes.ShouldInstall(version, true, true, "another") &&
            ManagerReleaseNotes.ShouldInstall(version, true, true, version),
            "restart requires explicit update, opt-in, verification and unchanged target");
        var notes = ManagerReleaseNotes.Parse("""
            # v0.4.1-04128

            - **更新** 和 `code`
            - [发布页](https://github.com/example)

            > 提醒

            > [!IMPORTANT]
            > 请保存设置

            ![示例](https://github.com/user-attachments/assets/123)

            | 名称 | 版本 |
            | --- | --- |
            | 正式 | 04128 |

            <script>ignore()</script>
            """);
        check(notes.OfType<HeadingBlock>().Any() && notes.OfType<ListBlock>().Any() && notes.OfType<Table>().Any() &&
              notes.OfType<QuoteBlock>().Any() && notes.OfType<AlertBlock>().Any() && notes.Descendants<LinkInline>().Count(x => x.IsImage) == 1 &&
              notes.Descendants<LinkInline>().Any(x => !x.IsImage) && notes.Descendants<EmphasisInline>().Any() &&
              notes.Descendants<CodeInline>().Any() && !notes.Descendants<HtmlInline>().Any() && !notes.OfType<HtmlBlock>().Any(),
              "native Markdown model preserves structured release content without executable HTML");
        check(ManagerReleaseNotes.Parse("更新说明", version)[0] is HeadingBlock { Level: 1 } &&
            ManagerReleaseNotes.Parse("\n# 已有标题", version).Count == 1,
            "release body includes a title without duplicating the Markdown heading");
        const string imageUrl = "https://github.com/user-attachments/assets/873dba6a-9e8e-4a4b-a2fe-8dd7cda43a16";
        const string tag = "<img width=\"1920\" height=\"1140\" alt=\"638E739F5FB29727B56653E1423815BA\" src=\"" + imageUrl + "\" />";
        var actual = ManagerReleaseNotes.Parse(tag + "\r\n# v0.4.1-04149\r\n\r\n## 关于页", "v0.4.1-04149");
        check(actual[0] is ParagraphBlock { Inline.FirstChild: LinkInline { IsImage: true, Url: imageUrl, NextSibling: null } } &&
              actual.OfType<HeadingBlock>().Count(h => h.Level == 1) == 1, "GitHub pasted image before H1 is a standalone image with one title");
        var html = ManagerReleaseNotes.Parse($"<IMG SRC='{imageUrl}?a=1&amp;b=2' alt='[x](y)' onload='ignored'>");
        check(html.Descendants<LinkInline>().Single().Url == imageUrl + "?a=1&b=2" && !html.Descendants<HtmlInline>().Any(),
            "decode HTML entities without executing attributes or interpreting alt as Markdown");
        var adjacent = ManagerReleaseNotes.Parse(tag + "\r\n说明\n" + tag, version);
        var grouped = adjacent.OfType<ParagraphBlock>().Single().Inline!;
        check(grouped.OfType<LinkInline>().Count(i => i.IsImage) == 2 && grouped.OfType<LiteralInline>().Any(i => i.Content.ToString() == "说明"),
              "adjacent GitHub pictures and caption are siblings");
        var samples = ManagerReleaseNotes.Parse($"~~~html\n{tag}\n~~~\n\n`{tag}`\n\n\\{tag}");
        check(!samples.Descendants<LinkInline>().Any(x => x.IsImage), "escaped and code example image tags stay literal");
        check(new[] { "file:///a", "http://github.com/a", "https://example.com/a", "https://github.com:4433/a",
            "https://name@github.com/a", "https://github.com.evil.test/a", "data:text/html,abc" }
            .All(url => !ManagerReleaseNotes.Parse($"<img src='{url}'>").Descendants<LinkInline>().Any(i => i.IsImage)),
            "HTML images require an allowed HTTPS host and port");
        check(!ManagerReleaseNotes.Parse($"<img data-src='{imageUrl}'>\n\n<img src='{imageUrl}' src='{imageUrl}'>")
            .Descendants<LinkInline>().Any(i => i.IsImage), "reject ambiguous image attributes");
        check(new[] { "javascript:alert(0)", "file:///C:/test", "http://example.com", "https://localhost/test",
            "https://name@example.com/", "https://127.0.0.1/file", "ms-settings:about" }
            .All(url => ManagerReleaseNotes.SafeUrl(url) == null) &&
            ManagerReleaseNotes.SafeUrl(AppInfo.ManagerMainRepo) != null &&
            !ManagerReleaseNotes.InlineImage(new Uri("https://github.com.example.com/test")) &&
            ManagerReleaseNotes.InlineImage(new Uri("https://git.lsfstudio.top:21619/test.png")),
            "release hyperlinks restrict schemes and remote image hosts");
        check(ManagerReleaseNotes.Size(965949).EndsWith("KiB") && ManagerReleaseNotes.Size(10000000).EndsWith("MiB"),
            "delta and full download sizes use appropriate units");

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
