// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SweetPotatoManager.Services;

internal static class ManagerReleaseNotes
{
    private static readonly MarkdownPipeline Pipeline = CreatePipeline();

    private static MarkdownPipeline CreatePipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .DisableHtml().UseAlertBlocks().UsePipeTables().UseEmphasisExtras().UseAutoLinks();
        builder.InlineParsers.Insert(0, new AttachmentParser());
        return builder.Build();
    }

    // GitHub pastes screenshots as <img>. Parse only that tag, leaving code spans,
    // fenced samples and all other HTML to the normal, HTML-disabled pipeline.
    private sealed class AttachmentParser : InlineParser
    {
        private static readonly Regex Tag = new(
            """\G<img(?:\s+(?<key>[\w:-]+)\s*=\s*(?:"(?<val>[^"<>]*)"|'(?<val>[^'<>]*)'))+\s*/?>""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        public AttachmentParser() => OpeningCharacters = ['<'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var tag = Tag.Match(slice.Text, slice.Start, Math.Min(4096, slice.Length));
            if (!tag.Success) return false;
            var keys = tag.Groups["key"].Captures;
            var values = tag.Groups["val"].Captures;
            string? src = null, alt = null;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Value.Equals("src", StringComparison.OrdinalIgnoreCase))
                {
                    if (src != null) return false;
                    src = WebUtility.HtmlDecode(values[i].Value);
                }
                else if (keys[i].Value.Equals("alt", StringComparison.OrdinalIgnoreCase))
                    alt = WebUtility.HtmlDecode(values[i].Value);
            }
            if (SafeUrl(src) is not { } uri || !InlineImage(uri)) return false;
            var image = new LinkInline { IsImage = true, IsClosed = true, Url = uri.AbsoluteUri };
            if (!string.IsNullOrWhiteSpace(alt)) image.AppendChild(new LiteralInline(alt));
            processor.Inline = image;
            slice.Start += tag.Length;
            return true;
        }
    }

    internal static MarkdownDocument Parse(string markdown, string? version = null)
    {
        const int limit = 96 * 1024;
        if (markdown.Length > limit) markdown = markdown[..limit] + "\n\n内容较长，请在发布页查看全文。";
        var document = Markdown.Parse(markdown.TrimStart('\uFEFF'), Pipeline);
        if (!string.IsNullOrEmpty(version) && !document.OfType<HeadingBlock>().Any(h => h.Level == 1))
        {
            var title = Markdown.Parse("# " + version, Pipeline);
            var heading = title[0];
            title.RemoveAt(0);
            document.Insert(0, heading);
        }
        return document;
    }

    internal static Uri? SafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        !uri.IsLoopback && uri.UserInfo.Length == 0 && uri.HostNameType == UriHostNameType.Dns ? uri : null;

    internal static bool InlineImage(Uri uri) => uri.Scheme == Uri.UriSchemeHttps &&
        ((uri.IsDefaultPort && uri.Host is "github.com" or "raw.githubusercontent.com" or "user-images.githubusercontent.com"
            or "user-attachments.githubusercontent.com" or "private-user-images.githubusercontent.com" or "camo.githubusercontent.com")
        || uri.Host == "git.lsfstudio.top" && uri.Port == 21619);

    internal static string InstalledNotes()
    {
        using var stream = typeof(ManagerReleaseNotes).Assembly.GetManifestResourceStream("ManagerRelease.md");
        if (stream == null) return "# " + AppInfo.Version;
        using var text = new StreamReader(stream);
        return text.ReadToEnd();
    }

    internal static string Size(long bytes) => bytes < 1048576
        ? $"{bytes / 1024d:F0} KiB" : $"{bytes / 1048576d:F1} MiB";

    internal static bool ShouldInstall(string? requestedTag, bool restart, bool ready, string actualTag) =>
        restart && ready && !string.IsNullOrEmpty(requestedTag) && requestedTag == actualTag;
}
