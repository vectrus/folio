using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using MdTableRow = Markdig.Extensions.Tables.TableRow;

namespace Folio.App.Help;

/// <summary>
/// Turns a help page into a WPF document. It does not use the WebView2 preview on purpose: help must also
/// open when WebView2 is the thing that is missing.
/// </summary>
internal static class HelpDocument
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();

    public static FlowDocument Build(string markdown, Action<string> openLink)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(32, 24, 32, 32),
            FontSize = 14,
            LineHeight = 21,
            TextAlignment = TextAlignment.Left,
        };
        document.SetResourceReference(FlowDocument.FontFamilyProperty, "UiFont");
        document.SetResourceReference(FlowDocument.ForegroundProperty, "InkBrush");
        AddBlocks(document.Blocks, Markdown.Parse(markdown, Pipeline), openLink);
        return document;
    }

    private static void AddBlocks(BlockCollection target, IEnumerable<MdBlock> blocks, Action<string> openLink)
    {
        foreach (MdBlock block in blocks)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    var title = new Paragraph
                    {
                        FontSize = heading.Level switch { 1 => 24, 2 => 17, _ => 15 },
                        LineHeight = heading.Level == 1 ? 32 : 24,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, heading.Level == 1 ? 0 : 20, 0, 6),
                        KeepWithNext = true,
                    };
                    title.SetResourceReference(TextElement.FontFamilyProperty, "DisplayFont");
                    AddInlines(title.Inlines, heading.Inline, openLink);
                    target.Add(title);
                    break;

                case ParagraphBlock paragraph:
                    var text = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                    AddInlines(text.Inlines, paragraph.Inline, openLink);
                    target.Add(text);
                    break;

                case CodeBlock code:
                    var pre = new Paragraph(new Run(code.Lines.ToString()))
                    {
                        Padding = new Thickness(12, 8, 12, 8),
                        Margin = new Thickness(0, 0, 0, 12),
                        BorderThickness = new Thickness(1),
                        FontSize = 13,
                    };
                    pre.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                    pre.SetResourceReference(TextElement.BackgroundProperty, "SubtleBrush");
                    pre.SetResourceReference(System.Windows.Documents.Block.BorderBrushProperty, "LineBrush");
                    target.Add(pre);
                    break;

                case ListBlock list:
                    var items = new List
                    {
                        MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(0, 0, 0, 10),
                        Padding = new Thickness(24, 0, 0, 0),
                    };
                    foreach (ListItemBlock item in list.OfType<ListItemBlock>())
                    {
                        var entry = new ListItem();
                        AddBlocks(entry.Blocks, item, openLink);
                        foreach (System.Windows.Documents.Block part in entry.Blocks)
                        {
                            part.Margin = new Thickness(0, 0, 0, 4);
                        }

                        items.ListItems.Add(entry);
                    }

                    target.Add(items);
                    break;

                case MdTable table:
                    target.Add(BuildTable(table, openLink));
                    break;
            }
        }
    }

    private static System.Windows.Documents.Table BuildTable(MdTable source, Action<string> openLink)
    {
        var table = new System.Windows.Documents.Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 14) };
        var rows = new TableRowGroup();
        table.RowGroups.Add(rows);

        List<MdTableRow> sourceRows = source.OfType<MdTableRow>().ToList();
        int columns = sourceRows.Max(r => r.Count);
        for (int i = 0; i < columns; i++)
        {
            // The first column holds a short name, the last one the explanation.
            table.Columns.Add(new TableColumn { Width = new GridLength(i == 0 ? 1 : 2, GridUnitType.Star) });
        }

        foreach (MdTableRow sourceRow in sourceRows)
        {
            var row = new System.Windows.Documents.TableRow();
            foreach (MdTableCell sourceCell in sourceRow.OfType<MdTableCell>())
            {
                var cell = new System.Windows.Documents.TableCell
                {
                    Padding = new Thickness(0, 6, 14, 6),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    FontWeight = sourceRow.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                };
                cell.SetResourceReference(System.Windows.Documents.TableCell.BorderBrushProperty, "LineBrush");
                AddBlocks(cell.Blocks, sourceCell, openLink);
                foreach (System.Windows.Documents.Block part in cell.Blocks)
                {
                    part.Margin = new Thickness(0);
                }

                row.Cells.Add(cell);
            }

            rows.Rows.Add(row);
        }

        return table;
    }

    private static void AddInlines(InlineCollection target, ContainerInline? source, Action<string> openLink)
    {
        for (MdInline? inline = source?.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;

                case CodeInline code:
                    var mono = new Run(code.Content) { FontSize = 13 };
                    mono.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                    mono.SetResourceReference(TextElement.BackgroundProperty, "PersonBackBrush");
                    target.Add(mono);
                    break;

                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                    AddInlines(span.Inlines, emphasis, openLink);
                    target.Add(span);
                    break;

                case LinkInline { IsImage: false } link:
                    string address = link.Url ?? string.Empty;
                    var hyperlink = new Hyperlink { ToolTip = address.StartsWith("help:", StringComparison.Ordinal) ? null : address };
                    hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
                    hyperlink.Click += (_, _) => openLink(address);
                    AddInlines(hyperlink.Inlines, link, openLink);
                    target.Add(hyperlink);
                    break;

                case LineBreakInline lineBreak:
                    target.Add(lineBreak.IsHard ? new LineBreak() : new Run(" "));
                    break;

                case ContainerInline container:
                    AddInlines(target, container, openLink);
                    break;
            }
        }
    }
}
