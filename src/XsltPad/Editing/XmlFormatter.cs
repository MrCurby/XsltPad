using System.Text;

namespace XsltPad.Editing;

/// <summary>
/// Indents XML by changing only the white space between tags. Elements that contain text keep
/// their content exactly as it is, because white space matters there.
/// </summary>
public static class XmlFormatter
{
    private const string Indentation = "  ";

    /// <param name="text">Has to be well-formed XML.</param>
    public static string Format(string text)
    {
        List<XmlToken> tokens = XmlScanner.Scan(text);
        string lineBreak = text.Contains("\r\n") ? "\r\n" : "\n";
        HashSet<int> verbatimElements = FindElementsWithText(text, tokens);
        var result = new StringBuilder(text.Length);
        int depth = 0;
        int verbatimDepth = 0;
        bool blankLineBefore = false;
        XmlTokenKind? previousKind = null;

        foreach (XmlToken token in tokens)
        {
            string content = text[token.Start..token.End];
            if (verbatimDepth > 0)
            {
                result.Append(content);
                verbatimDepth += DepthChange(token);
                previousKind = XmlTokenKind.EndTag;
                continue;
            }

            if (token.Kind == XmlTokenKind.Text)
            {
                // Only white space: other text is always inside of a verbatim element.
                blankLineBefore = content.Count(character => character == '\n') > 1;
                continue;
            }

            if (token.Kind == XmlTokenKind.EndTag)
            {
                depth--;
            }

            bool isElementWithoutContent =
                token.Kind == XmlTokenKind.EndTag && previousKind == XmlTokenKind.StartTag;
            if (previousKind is not null && !isElementWithoutContent)
            {
                result.Append(blankLineBefore ? lineBreak + lineBreak : lineBreak);
                result.Insert(result.Length, Indentation, depth);
            }

            result.Append(content);
            blankLineBefore = false;
            previousKind = token.Kind;
            if (verbatimElements.Contains(token.Start))
            {
                verbatimDepth = 1;
            }
            else if (token.Kind == XmlTokenKind.StartTag)
            {
                depth++;
            }
        }

        return result.Append(lineBreak).ToString();
    }

    private static int DepthChange(XmlToken token) =>
        token.Kind switch
        {
            XmlTokenKind.StartTag => 1,
            XmlTokenKind.EndTag => -1,
            _ => 0,
        };

    /// <returns>Offsets of the start tags whose content must stay as it is.</returns>
    private static HashSet<int> FindElementsWithText(string text, List<XmlToken> tokens)
    {
        var elementsWithText = new HashSet<int>();
        var openElements = new Stack<(XmlToken Tag, bool HasChildren, bool HasWhiteSpace)>();
        foreach (XmlToken token in tokens)
        {
            if (token.Kind == XmlTokenKind.EndTag)
            {
                var (tag, hasChildren, hasWhiteSpace) = openElements.Pop();
                if (hasWhiteSpace && !hasChildren)
                {
                    // Something like <xsl:text> </xsl:text>.
                    elementsWithText.Add(tag.Start);
                }

                continue;
            }

            if (openElements.Count > 0)
            {
                var parent = openElements.Pop();
                if (token.Kind == XmlTokenKind.Text && string.IsNullOrWhiteSpace(text[token.Start..token.End]))
                {
                    parent.HasWhiteSpace = true;
                }
                else if (token.Kind is XmlTokenKind.Text or XmlTokenKind.CharacterData)
                {
                    elementsWithText.Add(parent.Tag.Start);
                }
                else
                {
                    parent.HasChildren = true;
                }

                openElements.Push(parent);
            }

            if (token.Kind == XmlTokenKind.StartTag)
            {
                openElements.Push((token, false, false));
                string tagText = text[token.Start..token.End];
                if (tagText.Contains("xml:space=\"preserve\"") || tagText.Contains("xml:space='preserve'"))
                {
                    elementsWithText.Add(token.Start);
                }
            }
        }

        return elementsWithText;
    }
}
