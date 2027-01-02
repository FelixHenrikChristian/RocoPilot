using System.Text;

using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace RocoPilot.Helpers;

/// <summary>
/// Renders announcement Markdown AST into lightweight native WinUI 3 controls with full dark/light theme support.
/// </summary>
internal static class AnnouncementMarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    private static readonly FontFamily MonospaceFont = new("Consolas, Courier New");

    public static FrameworkElement Render(string? markdown)
    {
        var normalized = (markdown ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();

        var root = new StackPanel { Spacing = 8 };
        if (string.IsNullOrEmpty(normalized))
        {
            return root;
        }

        var document = Markdown.Parse(normalized, Pipeline);
        RenderContainerBlocks(document, root);
        return root;
    }

    private static void RenderContainerBlocks(ContainerBlock container, StackPanel target)
    {
        foreach (var block in container)
        {
            var element = RenderBlock(block);
            if (element is not null)
            {
                target.Children.Add(element);
            }
        }
    }

    private static FrameworkElement? RenderBlock(Markdig.Syntax.Block block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                return RenderHeading(heading);

            case ParagraphBlock paragraph:
                return RenderParagraph(paragraph.Inline);

            case ListBlock list:
                return RenderList(list);

            case QuoteBlock quote:
                return RenderQuote(quote);

            case CodeBlock codeBlock:
                return RenderCodeBlock(codeBlock);

            case ThematicBreakBlock:
                return new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 2, 0, 2),
                    Background = ResolveBrush("DividerStrokeColorDefaultBrush")
                };

            case ContainerBlock nestedContainer:
            {
                var panel = new StackPanel { Spacing = 6 };
                RenderContainerBlocks(nestedContainer, panel);
                return panel.Children.Count > 0 ? panel : null;
            }

            case LeafBlock leaf when leaf.Inline is not null:
                return RenderParagraph(leaf.Inline);

            default:
                return null;
        }
    }

    private static FrameworkElement? RenderHeading(HeadingBlock heading)
    {
        if (heading.Inline is null)
        {
            return null;
        }

        var fontSize = heading.Level switch
        {
            1 => 14.5,
            2 => 13.8,
            _ => 13.0
        };

        var paragraph = new Paragraph();
        AppendInlines(heading.Inline, paragraph.Inlines);
        if (paragraph.Inlines.Count == 0)
        {
            return null;
        }

        return new RichTextBlock
        {
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            LineHeight = fontSize + 6,
            Foreground = ResolveBrush("TextFillColorPrimaryBrush"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Blocks = { paragraph }
        };
    }

    private static FrameworkElement? RenderParagraph(ContainerInline? containerInline, double fontSize = 12.8)
    {
        if (containerInline is null)
        {
            return null;
        }

        var paragraph = new Paragraph();
        AppendInlines(containerInline, paragraph.Inlines);
        if (paragraph.Inlines.Count == 0)
        {
            return null;
        }

        return new RichTextBlock
        {
            FontSize = fontSize,
            LineHeight = 19.5,
            Foreground = ResolveBrush("TextFillColorPrimaryBrush"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Blocks = { paragraph }
        };
    }

    private static FrameworkElement? RenderList(ListBlock list)
    {
        var listPanel = new StackPanel { Spacing = 5 };
        var startNumber = 1;
        if (list.IsOrdered && int.TryParse(list.OrderedStart, out var parsedStart) && parsedStart > 0)
        {
            startNumber = parsedStart;
        }

        var itemIndex = 0;
        foreach (var child in list)
        {
            if (child is not ListItemBlock item)
            {
                continue;
            }

            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var markerText = list.IsOrdered
                ? $"{startNumber + itemIndex}."
                : "•";

            var marker = new TextBlock
            {
                Text = markerText,
                FontSize = 12.5,
                LineHeight = 19.5,
                MinWidth = list.IsOrdered ? 18 : 10,
                VerticalAlignment = VerticalAlignment.Top,
                Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush")
            };

            var contentStack = new StackPanel { Spacing = 4 };
            RenderContainerBlocks(item, contentStack);
            if (contentStack.Children.Count == 0)
            {
                continue;
            }

            Grid.SetColumn(marker, 0);
            Grid.SetColumn(contentStack, 1);
            row.Children.Add(marker);
            row.Children.Add(contentStack);
            listPanel.Children.Add(row);
            itemIndex++;
        }

        return listPanel.Children.Count > 0 ? listPanel : null;
    }

    private static FrameworkElement? RenderQuote(QuoteBlock quote)
    {
        var inner = new StackPanel { Spacing = 5 };
        RenderContainerBlocks(quote, inner);
        if (inner.Children.Count == 0)
        {
            return null;
        }

        var layout = new Grid { ColumnSpacing = 10 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = ResolveBrush("AccentFillColorDefaultBrush")
        };

        Grid.SetColumn(accentBar, 0);
        Grid.SetColumn(inner, 1);
        layout.Children.Add(accentBar);
        layout.Children.Add(inner);

        return new Border
        {
            Padding = new Thickness(10, 8, 12, 8),
            Background = ResolveBrush("SubtleFillColorSecondaryBrush"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = layout
        };
    }

    private static FrameworkElement? RenderCodeBlock(CodeBlock codeBlock)
    {
        var sb = new StringBuilder();
        var lines = codeBlock.Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append(lines.Lines[i].Slice.ToString());
        }

        var code = sb.ToString().TrimEnd();
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        return new Border
        {
            Padding = new Thickness(12, 9, 12, 9),
            Background = ResolveBrush("SubtleFillColorSecondaryBrush"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new TextBlock
            {
                Text = code,
                FontFamily = MonospaceFont,
                FontSize = 12,
                LineHeight = 18,
                Foreground = ResolveBrush("TextFillColorPrimaryBrush"),
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap
            }
        };
    }

    private static void AppendInlines(ContainerInline container, InlineCollection target)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                {
                    var text = literal.Content.ToString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        target.Add(new Run { Text = text });
                    }

                    break;
                }

                case LineBreakInline lineBreak:
                    if (lineBreak.IsHard)
                    {
                        target.Add(new LineBreak());
                    }
                    else
                    {
                        target.Add(new Run { Text = " " });
                    }

                    break;

                case CodeInline codeInline:
                    if (!string.IsNullOrEmpty(codeInline.Content))
                    {
                        var codeSpan = new Span
                        {
                            FontFamily = MonospaceFont,
                            Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush")
                        };
                        codeSpan.Inlines.Add(new Run { Text = codeInline.Content });
                        target.Add(codeSpan);
                    }

                    break;

                case EmphasisInline emphasis:
                {
                    Span span = emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                    AppendInlines(emphasis, span.Inlines);
                    if (span.Inlines.Count > 0)
                    {
                        target.Add(span);
                    }

                    break;
                }

                case LinkInline link:
                    AppendLinkInline(link, target);
                    break;

                case AutolinkInline autolink:
                    AppendSafeUrlRun(autolink.Url, autolink.Url, target);
                    break;

                case ContainerInline nested:
                    AppendInlines(nested, target);
                    break;
            }
        }
    }

    private static void AppendLinkInline(LinkInline link, InlineCollection target)
    {
        if (!string.IsNullOrWhiteSpace(link.Url)
            && Uri.TryCreate(link.Url.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            var hyperlink = new Hyperlink { NavigateUri = uri };
            AppendInlines(link, hyperlink.Inlines);
            if (hyperlink.Inlines.Count == 0)
            {
                hyperlink.Inlines.Add(new Run { Text = uri.AbsoluteUri });
            }

            target.Add(hyperlink);
            return;
        }

        var fallbackSpan = new Span();
        AppendInlines(link, fallbackSpan.Inlines);
        if (fallbackSpan.Inlines.Count > 0)
        {
            target.Add(fallbackSpan);
        }
    }

    private static void AppendSafeUrlRun(string? url, string? label, InlineCollection target)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var trimmed = url.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            var hyperlink = new Hyperlink { NavigateUri = uri };
            hyperlink.Inlines.Add(new Run { Text = string.IsNullOrWhiteSpace(label) ? trimmed : label.Trim() });
            target.Add(hyperlink);
        }
        else
        {
            target.Add(new Run { Text = string.IsNullOrWhiteSpace(label) ? trimmed : label.Trim() });
        }
    }

    private static Brush ResolveBrush(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var resource) == true
            && resource is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Microsoft.UI.Colors.White);
    }
}
