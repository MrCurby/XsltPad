using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace XsltPad.Editing;

/// <summary>
/// Shows where elements open and close: a line along each element, and for the one around the caret
/// a stronger line and marked tags.
/// </summary>
public sealed class BlockRenderer : IBackgroundRenderer
{
    private ITextSourceVersion? scannedVersion;
    private List<Block> blocks = [];

    public bool IsEnabled { get; set; } = true;

    public int CaretOffset { get; set; }

    public IBrush? LineBrush { get; set; }

    public IBrush? CurrentLineBrush { get; set; }

    public IBrush? CurrentTagBrush { get; set; }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!IsEnabled || textView.Document is not { } document || textView.VisualLines.Count == 0)
        {
            return;
        }

        if (scannedVersion != document.Version)
        {
            scannedVersion = document.Version;
            blocks = FindBlocks(document, textView.Options.IndentationSize);
        }

        // Inner elements end first, so the first one around the caret is the innermost.
        Block? currentBlock = blocks.Find(block =>
            block.Element.StartTag.Start <= CaretOffset && CaretOffset <= block.Element.EndTag.End
        );
        if (currentBlock is not null)
        {
            // Including the bracket in front of the name.
            XmlToken startTag = currentBlock.Element.StartTag;
            MarkTag(textView, drawingContext, startTag.Start, startTag.Name.Length + 1);
            XmlToken endTag = currentBlock.Element.EndTag;
            MarkTag(textView, drawingContext, endTag.Start, endTag.End - endTag.Start);
        }

        DrawLines(textView, drawingContext, document, currentBlock);
    }

    private void DrawLines(
        TextView textView,
        DrawingContext drawingContext,
        TextDocument document,
        Block? currentBlock
    )
    {
        int firstVisibleLine = textView.VisualLines[0].FirstDocumentLine.LineNumber;
        int lastVisibleLine = textView.VisualLines[^1].LastDocumentLine.LineNumber;
        List<Block> visibleBlocks = blocks.FindAll(block =>
            block.StartLine < lastVisibleLine && block.EndLine > firstVisibleLine
        );
        foreach (VisualLine visualLine in textView.VisualLines)
        {
            DocumentLine documentLine = visualLine.FirstDocumentLine;
            int lineNumber = documentLine.LineNumber;
            int? textColumn = TextColumn(document, documentLine, textView.Options.IndentationSize);
            foreach (Block block in visibleBlocks)
            {
                // Text that is not indented would be crossed by the line.
                if (lineNumber <= block.StartLine || lineNumber >= block.EndLine || textColumn <= block.Column)
                {
                    continue;
                }

                double left = Math.Floor(block.Column * textView.WideSpaceWidth - textView.ScrollOffset.X);
                IBrush? brush = block == currentBlock ? CurrentLineBrush : LineBrush;
                if (left >= 0 && brush is not null)
                {
                    double top = visualLine.VisualTop - textView.ScrollOffset.Y;
                    drawingContext.FillRectangle(brush, new Rect(left, top, 1, visualLine.Height));
                }
            }
        }
    }

    private void MarkTag(TextView textView, DrawingContext drawingContext, int offset, int length)
    {
        var segment = new TextSegment { StartOffset = offset, Length = length };
        foreach (Rect rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            drawingContext.DrawRectangle(CurrentTagBrush, null, new RoundedRect(rectangle, 3));
        }
    }

    private static List<Block> FindBlocks(TextDocument document, int indentationSize) =>
        XmlScanner
            .Elements(XmlScanner.Scan(document.Text))
            .Select(element =>
            {
                DocumentLine startLine = document.GetLineByOffset(element.StartTag.Start);
                return new Block(
                    element,
                    startLine.LineNumber,
                    document.GetLineByOffset(element.EndTag.Start).LineNumber,
                    TextColumn(document, startLine, indentationSize) ?? 0
                );
            })
            .ToList();

    /// <returns>The column where the text of the line begins, from 0; null for an empty line.</returns>
    private static int? TextColumn(TextDocument document, DocumentLine line, int indentationSize)
    {
        int column = 0;
        for (int offset = line.Offset; offset < line.EndOffset; offset++)
        {
            switch (document.GetCharAt(offset))
            {
                case ' ':
                    column++;
                    break;
                case '\t':
                    column += indentationSize - column % indentationSize;
                    break;
                default:
                    return column;
            }
        }

        return null;
    }

    /// <param name="Column">Where the line along the element is drawn.</param>
    private sealed record Block(XmlElementTags Element, int StartLine, int EndLine, int Column);
}
