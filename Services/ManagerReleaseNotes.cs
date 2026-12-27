using Markdig;
using Markdig.Syntax;

namespace SweetPotatoManager.Services;

internal static class ManagerReleaseNotes
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UseAlertBlocks().UsePipeTables().UseEmphasisExtras().UseAutoLinks().Build();

    internal static MarkdownDocument Parse(string markdown)
    {
        const int limit = 96 * 1024;
        if (markdown.Length > limit) markdown = markdown[..limit] + "\n\n内容较长，请在发布页查看全文。";
        return Markdown.Parse(markdown, Pipeline);
    }

    internal static Uri? SafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        !uri.IsLoopback && uri.UserInfo.Length == 0 && uri.HostNameType == UriHostNameType.Dns ? uri : null;

    internal static bool InlineImage(Uri uri) => uri.Scheme == Uri.UriSchemeHttps &&
        ((uri.IsDefaultPort && uri.Host is "github.com" or "raw.githubusercontent.com" or "user-images.githubusercontent.com"
            or "user-attachments.githubusercontent.com" or "private-user-images.githubusercontent.com" or "camo.githubusercontent.com")
        || uri.Host == "git.lsfstudio.top" && uri.Port == 21619);

    internal static string WithTitle(string version, string markdown)
    {
        var body = markdown.TrimStart('\uFEFF', '\r', '\n', ' ', '\t');
        return body.StartsWith("# ", StringComparison.Ordinal) ? body : $"# {version}\n\n{body}";
    }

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
