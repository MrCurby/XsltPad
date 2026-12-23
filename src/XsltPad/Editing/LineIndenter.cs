using AvaloniaEdit.Document;
using AvaloniaEdit.Indentation;

namespace XsltPad.Editing;

/// <summary>Indents the new line after Enter.</summary>
public sealed class LineIndenter : IIndentationStrategy
{
    public void IndentLine(TextDocument document, DocumentLine line)
    {
        if (line.PreviousLine is { Length: > 0 } previousLine)
        {
            ISegment blanks = TextUtilities.GetWhitespaceAfter(document, previousLine.Offset);
            if (blanks.Length == previousLine.Length)
            {
                // An empty line needs no indentation.
                document.Remove(blanks);
            }
        }

        string indentation = SmartIndentation.IndentationAt(document.Text, line.Offset);
        ISegment oldIndentation = TextUtilities.GetWhitespaceAfter(document, line.Offset);
        // This way of replacing moves the caret behind the indentation.
        document.Replace(
            oldIndentation.Offset,
            oldIndentation.Length,
            indentation,
            OffsetChangeMappingType.RemoveAndInsert
        );
    }

    public void IndentLines(TextDocument document, int beginLine, int endLine)
    {
        for (int lineNumber = beginLine; lineNumber <= endLine; lineNumber++)
        {
            IndentLine(document, document.GetLineByNumber(lineNumber));
        }
    }
}
