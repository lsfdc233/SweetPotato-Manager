// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Markdig.Extensions.Alerts;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.UI.Text;
using Block = Markdig.Syntax.Block;
using Span = Microsoft.UI.Xaml.Documents.Span;

namespace SweetPotatoManager.Views;

/// <summary>只创建原生阅读控件，不将发布内容作为 HTML、XAML 或命令执行。</summary>
internal sealed class ReleaseArticle(Action<string>? openDocument)
{
    private int _remaining = 1600;
    private int _images = 8;

    internal static void Render(StackPanel panel, string markdown, string version, Action<string>? openDocument = null)
    {
        panel.Children.Clear();
        try
        {
            // Release summaries are bounded. A local license must remain readable in full.
            if (openDocument != null && markdown.Length > 96 * 1024)
            {
                panel.Children.Add(Text(markdown));
                return;
            }
            var renderer = new ReleaseArticle(openDocument);
            renderer.Blocks(panel, ManagerReleaseNotes.Parse(markdown, version));
            if (openDocument != null && renderer._remaining <= 0)
            {
                panel.Children.Clear();
                panel.Children.Add(Text(markdown));
            }
        }
        catch (Exception)
        {
            panel.Children.Clear();
            panel.Children.Add(Text(openDocument != null ? markdown : markdown[..Math.Min(markdown.Length, 32000)]));
        }
    }

    private static TextBlock Text(string value = "") => new()
    {
        Text = value, FontSize = 15, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        LineHeight = 24
    };

    private Style GetStyle(string key) => (Style)Application.Current.Resources[key];

    private void Blocks(StackPanel panel, ContainerBlock blocks)
    {
        foreach (Block block in blocks)
        {
            if (--_remaining <= 0)
            {
                if (_remaining == 0) panel.Children.Add(Text("内容较长，请在发布页面查看全文。"));
                break;
            }
            switch (block)
            {
                case ThematicBreakBlock:
                    panel.Children.Add(new Border { Style = GetStyle("ArticleDivider") });
                    break;
                case CodeBlock code:
                    var sample = Text(code.Lines.ToString());
                    sample.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                    sample.FontSize = 13;
                    panel.Children.Add(new Border { Child = sample, Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
                        Style = GetStyle("ArticleCode") });
                    break;
                case ContainerBlock quote when quote is QuoteBlock or AlertBlock:
                    var quoteBody = new StackPanel { Spacing = 6 };
                    if (quote is AlertBlock alert)
                    {
                        var title = alert.Kind.ToString().ToUpperInvariant() switch
                        {
                            "NOTE" => "说明", "TIP" => "提示", "IMPORTANT" => "重要",
                            "WARNING" => "警告", "CAUTION" => "注意", _ => "提醒"
                        };
                        quoteBody.Children.Add(new TextBlock { Text = title, FontSize = 16,
                            FontWeight = FontWeights.SemiBold, Style = GetStyle("ArticleAlert") });
                    }
                    Blocks(quoteBody, quote);
                    panel.Children.Add(new Border { Child = quoteBody, Padding = new Thickness(14, 4, 4, 4),
                        Style = GetStyle("ArticleQuote"), BorderThickness = new Thickness(4, 0, 0, 0) });
                    break;
                case ListBlock list:
                    var items = new StackPanel { Spacing = 7 };
                    int number = int.TryParse(list.OrderedStart, out int start) ? start : 1;
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        if (_remaining <= 0) break;
                        var row = new Grid { ColumnSpacing = 8 };
                        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                        row.ColumnDefinitions.Add(new());
                        var marker = Text(list.IsOrdered ? $"{number++}." : "•");
                        marker.MinWidth = 14;
                        marker.TextAlignment = TextAlignment.Right;
                        row.Children.Add(marker);
                        var body = new StackPanel { Spacing = 5 };
                        Grid.SetColumn(body, 1);
                        Blocks(body, item);
                        row.Children.Add(body);
                        items.Children.Add(row);
                    }
                    panel.Children.Add(items);
                    break;
                case Table table:
                    foreach (var row in table.OfType<TableRow>())
                    {
                        if (_remaining <= 0) break;
                        var grid = new Grid { ColumnSpacing = 8, Padding = new Thickness(6),
                            Style = GetStyle(row.IsHeader ? "ArticleTableHeader" : "ArticleTableRow") };
                        foreach (var cell in row.OfType<TableCell>().Take(12))
                        {
                            var column = new StackPanel();
                            Grid.SetColumn(column, grid.ColumnDefinitions.Count);
                            grid.ColumnDefinitions.Add(new());
                            Blocks(column, cell);
                            grid.Children.Add(column);
                        }
                        panel.Children.Add(grid);
                    }
                    break;
                case LeafBlock { Inline: { } inline }:
                    if (block is ParagraphBlock && inline.Any(i => i is LinkInline { IsImage: true }))
                    {
                        PictureParagraph(panel, inline);
                        break;
                    }
                    var text = Text();
                    if (block is HeadingBlock heading)
                    {
                        text.FontWeight = FontWeights.SemiBold;
                        text.FontSize = heading.Level switch { 1 => 30, 2 => 21, _ => 17 };
                        text.LineHeight = text.FontSize + 10;
                        text.Margin = new Thickness(0, panel.Children.Count > 0 ? 10 : 0, 0, 0);
                    }
                    Inlines(text.Inlines, inline);
                    panel.Children.Add(text);
                    if (block is HeadingBlock { Level: 1 })
                        panel.Children.Add(new Border { Style = GetStyle("ArticleDivider") });
                    break;
                case ContainerBlock group: Blocks(panel, group); break;
            }
        }
    }

    // GitHub can put adjacent pictures and their captions in one paragraph.
    private void PictureParagraph(StackPanel panel, ContainerInline paragraph)
    {
        TextBlock? text = null;
        foreach (var item in paragraph)
        {
            if (_remaining <= 0) break;
            if (_images > 0 && item is LinkInline { IsImage: true } image &&
                ManagerReleaseNotes.SafeUrl(image.Url) is { } uri && ManagerReleaseNotes.InlineImage(uri))
            {
                _images--;
                _remaining--;
                var preview = new Image { Stretch = Stretch.Uniform, MaxHeight = 500 };
                var link = new HyperlinkButton { Content = preview, NavigateUri = uri, Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var alt = (image.FirstChild as LiteralInline)?.Content.ToString();
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, string.IsNullOrWhiteSpace(alt) ? "查看原图" : alt);
                preview.ImageFailed += (_, _) => link.Content = "在浏览器中查看图片";
                preview.Source = new BitmapImage { DecodePixelWidth = 1300, UriSource = uri };
                panel.Children.Add(link);
                text = null;
                continue;
            }
            if (item is LineBreakInline && (text == null || item.NextSibling is LinkInline { IsImage: true })) continue;
            if (text == null) panel.Children.Add(text = Text());
            Inlines(text.Inlines, [item]);
        }
    }

    private void Inlines(InlineCollection elements, IEnumerable<Markdig.Syntax.Inlines.Inline> container)
    {
        foreach (var item in container)
        {
            if (--_remaining <= 0) break;
            switch (item)
            {
                case LiteralInline literal: elements.Add(new Run { Text = literal.Content.ToString() }); break;
                case HtmlEntityInline entity: elements.Add(new Run { Text = entity.Transcoded.ToString() }); break;
                case LineBreakInline: elements.Add(new LineBreak()); break;
                case CodeInline code:
                    elements.Add(new Run { Text = code.Content, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                        FontWeight = FontWeights.SemiBold, FontSize = 14 });
                    break;
                case EmphasisInline emphasis:
                    var style = new Span();
                    if (emphasis.DelimiterChar == '~') style.TextDecorations = TextDecorations.Strikethrough;
                    else if (emphasis.DelimiterCount >= 2) style.FontWeight = FontWeights.Bold;
                    else style.FontStyle = FontStyle.Italic;
                    Inlines(style.Inlines, emphasis);
                    elements.Add(style);
                    break;
                case LinkInline { IsImage: true } image:
                    // Linked badges use alt text inside the parent hyperlink.
                    Inlines(elements, image);
                    break;
                case LinkInline local when openDocument != null && local.Url is { } path &&
                    (path == "LICENSE" || path == "NOTICE" || path.StartsWith("licenses/", StringComparison.OrdinalIgnoreCase)):
                    var document = new Hyperlink();
                    document.Click += (_, _) => openDocument(path);
                    Inlines(document.Inlines, local);
                    elements.Add(document);
                    break;
                case LinkInline link when ManagerReleaseNotes.SafeUrl(link.Url) is { } uri:
                    var action = new Hyperlink { NavigateUri = uri };
                    Inlines(action.Inlines, link);
                    if (action.Inlines.Count == 0) action.Inlines.Add(new Run { Text = uri.Host });
                    elements.Add(action);
                    break;
                case AutolinkInline auto when ManagerReleaseNotes.SafeUrl(auto.Url) is { } target:
                    var anchor = new Hyperlink { NavigateUri = target };
                    anchor.Inlines.Add(new Run { Text = auto.Url });
                    elements.Add(anchor);
                    break;
                case ContainerInline nested: Inlines(elements, nested); break;
            }
        }
    }
}
