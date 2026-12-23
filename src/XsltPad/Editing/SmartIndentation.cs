namespace XsltPad.Editing;

/// <param name="Caret">Where the caret is after the change.</param>
public readonly record struct TextEdit(int Start, int Length, string Replacement, int Caret);

/// <summary>
/// Works out how far a line belongs to be indented, and what the keys do with white space. A key
/// for which null is returned does what it normally does.
/// </summary>
public static class SmartIndentation
{
    /// <summary>The indentation that fits the structure and the lines above.</summary>
    /// <param name="lineStart">Offset of the first character of the line.</param>
    public static string IndentationAt(string text, int lineStart)
    {
        // For each open element: its name, and the indentation of its last content that began a line.
        var openElements = new List<(string Name, string Indentation, string? Content)>();
        string? topLevelContent = null;
        foreach (XmlToken token in XmlScanner.Scan(text))
        {
            if (token.Start >= lineStart)
            {
                break;
            }

            bool isUnfinished = !token.IsComplete && token.End == text.Length;
            if (token.Kind != XmlTokenKind.Text && (token.End > lineStart || isUnfinished))
            {
                return IndentationInsideToken(text, token, lineStart);
            }

            if (token.Kind == XmlTokenKind.EndTag)
            {
                int index = openElements.FindLastIndex(element => element.Name == token.Name);
                if (index >= 0)
                {
                    openElements.RemoveRange(index, openElements.Count - index);
                }

                continue;
            }

            string? content =
                token.Kind == XmlTokenKind.Text
                    ? IndentationOfLastTextLine(text, token.Start, Math.Min(token.End, lineStart))
                : IsFirstInLine(text, token.Start) ? IndentationOfLine(text, token.Start)
                : null;
            if (content is not null)
            {
                if (openElements.Count > 0)
                {
                    openElements[^1] = openElements[^1] with { Content = content };
                }
                else
                {
                    topLevelContent = content;
                }
            }

            if (token is { Kind: XmlTokenKind.StartTag, IsComplete: true })
            {
                openElements.Add((token.Name, IndentationOfLine(text, token.Start), null));
            }
        }

        if (openElements.Count == 0)
        {
            return topLevelContent ?? "";
        }

        var parent = openElements[^1];
        int contentStart = SkipBlanks(text, lineStart);
        if (string.CompareOrdinal(text, contentStart, "</", 0, 2) == 0)
        {
            int nameStart = contentStart + 2;
            int nameEnd = nameStart;
            while (nameEnd < text.Length && XmlScanner.IsNameCharacter(text[nameEnd]))
            {
                nameEnd++;
            }

            int index = openElements.FindLastIndex(element => element.Name == text[nameStart..nameEnd]);
            return index >= 0 ? openElements[index].Indentation : parent.Indentation;
        }

        return parent.Content ?? parent.Indentation + IndentationStep(parent.Indentation);
    }

    /// <summary>
    /// In front of the text of a line: removes white space down to the right indentation, or goes
    /// up to the line before when there is not more than that.
    /// </summary>
    public static TextEdit? Backspace(string text, int caret)
    {
        int lineStart = LineStart(text, caret);
        int contentStart = SkipBlanks(text, lineStart);
        if (lineStart == 0 || caret > contentStart)
        {
            return null;
        }

        string indentation = IndentationAt(text, lineStart);
        if (caret - lineStart > indentation.Length)
        {
            return Replace(lineStart, contentStart, indentation);
        }

        int previousLineEnd = LineEndBefore(text, lineStart);
        int previousLineStart = LineStart(text, previousLineEnd);
        if (SkipBlanks(text, previousLineStart) == previousLineEnd)
        {
            // The line before is empty: the text moves up and stays indented.
            return Replace(previousLineStart, contentStart, indentation);
        }

        return Join(text, previousLineEnd, lineStart);
    }

    /// <summary>At the end of a line: brings up the next line without its indentation.</summary>
    public static TextEdit? Delete(string text, int caret)
    {
        int lineEnd = SkipBlanks(text, caret);
        int lineBreak = text.IndexOf('\n', caret);
        if (lineBreak < 0 || lineEnd != LineEndBefore(text, lineBreak + 1))
        {
            return null;
        }

        int lineStart = LineStart(text, caret);
        int nextLineStart = lineBreak + 1;
        if (SkipBlanks(text, lineStart) == lineEnd)
        {
            // The line is empty: only the line itself goes.
            string nextIndentation = text[nextLineStart..SkipBlanks(text, nextLineStart)];
            return Replace(lineStart, nextLineStart + nextIndentation.Length, nextIndentation);
        }

        TextEdit edit = Join(text, lineEnd, nextLineStart);
        return edit with { Caret = edit.Start };
    }

    /// <summary>Between a start tag and its end tag: puts the caret on a line of its own.</summary>
    public static TextEdit? Enter(string text, int caret)
    {
        List<XmlToken> tokens = XmlScanner.Scan(text);
        int index = tokens.FindIndex(token => token.End == caret);
        if (
            index < 0
            || index + 1 >= tokens.Count
            || tokens[index] is not { Kind: XmlTokenKind.StartTag, IsComplete: true }
            || tokens[index + 1].Kind != XmlTokenKind.EndTag
        )
        {
            return null;
        }

        string lineBreak = text.Contains("\r\n") ? "\r\n" : "\n";
        string outer = IndentationOfLine(text, tokens[index].Start);
        string beforeCaret = lineBreak + outer + IndentationStep(outer);
        return new TextEdit(caret, 0, beforeCaret + lineBreak + outer, caret + beforeCaret.Length);
    }

    /// <summary>In front of the text of a line that is not indented far enough: indents it.</summary>
    public static TextEdit? Tab(string text, int caret)
    {
        int lineStart = LineStart(text, caret);
        int contentStart = SkipBlanks(text, lineStart);
        if (caret > contentStart)
        {
            return null;
        }

        string indentation = IndentationAt(text, lineStart);
        return caret - lineStart < indentation.Length ? Replace(lineStart, contentStart, indentation) : null;
    }

    /// <summary>After typing the beginning of a tag as the first text of a line: indents the line.</summary>
    public static TextEdit? TagBegun(string text, int caret)
    {
        int lineStart = LineStart(text, caret);
        int contentStart = SkipBlanks(text, lineStart);
        if (text[contentStart..caret] is not ("<" or "</"))
        {
            return null;
        }

        string indentation = IndentationAt(text, lineStart);
        return indentation == text[lineStart..contentStart]
            ? null
            : Replace(lineStart, contentStart, indentation) with
            {
                Caret = lineStart + indentation.Length + caret - contentStart,
            };
    }

    private static TextEdit Replace(int start, int end, string replacement) =>
        new(start, end - start, replacement, start + replacement.Length);

    private static TextEdit Join(string text, int lineEnd, int nextLineStart)
    {
        int start = lineEnd;
        while (start > 0 && text[start - 1] is ' ' or '\t')
        {
            start--;
        }

        int end = SkipBlanks(text, nextLineStart);
        bool nextLineIsEmpty = end == text.Length || text[end] is '\r' or '\n';
        // Words and attributes must not grow together.
        bool needsSpace =
            !nextLineIsEmpty
            && start > 0
            && text[start - 1] is not ('>' or '\n')
            && text[end] is not ('<' or '>' or '/');
        return Replace(start, end, needsSpace ? " " : "");
    }

    private static string IndentationInsideToken(string text, XmlToken token, int lineStart)
    {
        // Attributes, or the text of a comment: like the line before, unless the token begins there.
        int previousLineEnd = LineEndBefore(text, lineStart);
        int previousLineStart = LineStart(text, previousLineEnd);
        while (previousLineStart > token.Start && SkipBlanks(text, previousLineStart) == previousLineEnd)
        {
            previousLineEnd = LineEndBefore(text, previousLineStart);
            previousLineStart = LineStart(text, previousLineEnd);
        }

        string indentation = IndentationOfLine(text, previousLineStart);
        string step = IndentationStep(indentation);
        return previousLineStart > token.Start ? indentation : indentation + step + step;
    }

    private static string? IndentationOfLastTextLine(string text, int start, int end)
    {
        string? indentation = null;
        for (int lineBreak = text.IndexOf('\n', start, end - start); lineBreak >= 0; )
        {
            int contentStart = SkipBlanks(text, lineBreak + 1);
            if (contentStart < end && text[contentStart] is not ('\r' or '\n'))
            {
                indentation = text[(lineBreak + 1)..contentStart];
            }

            lineBreak = text.IndexOf('\n', lineBreak + 1, end - lineBreak - 1);
        }

        return indentation;
    }

    private static string IndentationStep(string indentation) => indentation.Contains('\t') ? "\t" : "  ";

    private static bool IsFirstInLine(string text, int offset) =>
        SkipBlanks(text, LineStart(text, offset)) == offset;

    private static string IndentationOfLine(string text, int offset)
    {
        int lineStart = LineStart(text, offset);
        return text[lineStart..SkipBlanks(text, lineStart)];
    }

    private static int LineStart(string text, int offset) =>
        offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;

    private static int LineEndBefore(string text, int lineStart) =>
        lineStart > 1 && text[lineStart - 2] == '\r' ? lineStart - 2 : lineStart - 1;

    private static int SkipBlanks(string text, int offset)
    {
        while (offset < text.Length && text[offset] is ' ' or '\t')
        {
            offset++;
        }

        return offset;
    }
}
