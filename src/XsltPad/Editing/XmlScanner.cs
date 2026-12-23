using System.Text.RegularExpressions;

namespace XsltPad.Editing;

public enum XmlTokenKind
{
    Text,
    CharacterData,
    StartTag,
    EmptyElementTag,
    EndTag,
    Comment,

    /// <summary>XML declaration or processing instruction.</summary>
    Instruction,
    DocumentType,
}

/// <param name="End">Offset after the last character.</param>
/// <param name="Name">Name of the element; empty for everything but tags.</param>
/// <param name="IsComplete">False when the text ends before the token does.</param>
public readonly record struct XmlToken(
    XmlTokenKind Kind,
    int Start,
    int End,
    string Name = "",
    bool IsComplete = true
);

/// <param name="ValueStart">Offset of the first character between the quotes.</param>
public readonly record struct XmlAttribute(string Name, string Value, int ValueStart);

/// <summary>The tags of an element that is not empty.</summary>
public readonly record struct XmlElementTags(XmlToken StartTag, XmlToken EndTag);

/// <summary>Splits XML into tokens. Unlike a parser it copes with half-written documents.</summary>
public static partial class XmlScanner
{
    public static List<XmlToken> Scan(string text)
    {
        var tokens = new List<XmlToken>();
        int offset = 0;
        while (offset < text.Length)
        {
            XmlToken token = ReadToken(text, offset);
            tokens.Add(token);
            offset = token.End;
        }

        return tokens;
    }

    /// <param name="tag">The text of a tag; it may be unfinished.</param>
    /// <param name="tagStart">Offset of the tag in the document.</param>
    public static IEnumerable<XmlAttribute> Attributes(string tag, int tagStart = 0) =>
        Attribute()
            .Matches(tag)
            .Select(match => new XmlAttribute(
                match.Groups["name"].Value,
                match.Groups["value"].Value,
                tagStart + match.Groups["value"].Index
            ));

    /// <summary>The start tags that are still open after the last token, outermost first.</summary>
    public static List<XmlToken> OpenElements(IEnumerable<XmlToken> tokens) => MatchTags(tokens).OpenElements;

    /// <summary>The elements that have both tags, in the order in which they end.</summary>
    public static List<XmlElementTags> Elements(IEnumerable<XmlToken> tokens) => MatchTags(tokens).Elements;

    /// <summary>
    /// From the opening tag of an element to the closing one; from anywhere else in the element to
    /// the opening one.
    /// </summary>
    /// <returns>The offset of the name in the tag, or null outside of all elements.</returns>
    public static int? FindMatchingTag(string text, int offset)
    {
        // Inner elements end first, so the first one around the offset is the innermost.
        foreach (XmlElementTags element in Elements(Scan(text)))
        {
            if (element.StartTag.Start <= offset && offset <= element.EndTag.End)
            {
                return offset <= element.StartTag.End ? element.EndTag.Start + 2 : element.StartTag.Start + 1;
            }
        }

        return null;
    }

    public static bool IsInTagWithPartner(string text, int offset) =>
        Elements(Scan(text))
            .SelectMany(element => new[] { element.StartTag, element.EndTag })
            .Any(tag => tag.Start < offset && offset < tag.End);

    private static (List<XmlElementTags> Elements, List<XmlToken> OpenElements) MatchTags(
        IEnumerable<XmlToken> tokens
    )
    {
        var elements = new List<XmlElementTags>();
        var openElements = new List<XmlToken>();
        foreach (XmlToken token in tokens.Where(token => token.IsComplete))
        {
            if (token.Kind == XmlTokenKind.StartTag)
            {
                openElements.Add(token);
            }
            else if (token.Kind == XmlTokenKind.EndTag)
            {
                int startTagIndex = openElements.FindLastIndex(element => element.Name == token.Name);
                if (startTagIndex >= 0)
                {
                    elements.Add(new XmlElementTags(openElements[startTagIndex], token));
                    openElements.RemoveRange(startTagIndex, openElements.Count - startTagIndex);
                }
            }
        }

        return (elements, openElements);
    }

    public static bool IsNameCharacter(char character) =>
        char.IsLetterOrDigit(character) || character is '_' or '-' or '.' or ':';

    private static XmlToken ReadToken(string text, int start)
    {
        if (text[start] != '<')
        {
            int nextTag = text.IndexOf('<', start);
            return new XmlToken(XmlTokenKind.Text, start, nextTag < 0 ? text.Length : nextTag);
        }

        if (StartsWith(text, start, "<!--"))
        {
            return ReadUntil(text, start, start + 4, "-->", XmlTokenKind.Comment);
        }

        if (StartsWith(text, start, "<![CDATA["))
        {
            return ReadUntil(text, start, start + 9, "]]>", XmlTokenKind.CharacterData);
        }

        if (StartsWith(text, start, "<?"))
        {
            return ReadUntil(text, start, start + 2, "?>", XmlTokenKind.Instruction);
        }

        if (StartsWith(text, start, "<!"))
        {
            int subset = text.IndexOf('[', start);
            int firstEnd = text.IndexOf('>', start);
            int subsetEnd = subset >= 0 && subset < firstEnd ? text.IndexOf(']', subset) : start;
            return ReadUntil(
                text,
                start,
                subsetEnd < 0 ? text.Length : subsetEnd,
                ">",
                XmlTokenKind.DocumentType
            );
        }

        return ReadTag(text, start);
    }

    private static XmlToken ReadTag(string text, int start)
    {
        bool isEndTag = StartsWith(text, start, "</");
        int nameStart = start + (isEndTag ? 2 : 1);
        int nameEnd = nameStart;
        while (nameEnd < text.Length && IsNameCharacter(text[nameEnd]))
        {
            nameEnd++;
        }

        string name = text[nameStart..nameEnd];
        char quote = '\0';
        for (int offset = nameEnd; offset < text.Length; offset++)
        {
            char character = text[offset];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                XmlTokenKind kind =
                    isEndTag ? XmlTokenKind.EndTag
                    : text[offset - 1] == '/' ? XmlTokenKind.EmptyElementTag
                    : XmlTokenKind.StartTag;
                return new XmlToken(kind, start, offset + 1, name);
            }
            else if (character == '<')
            {
                // The tag was never closed; the next one starts here.
                return new XmlToken(UnfinishedKind(isEndTag), start, offset, name, IsComplete: false);
            }
        }

        return new XmlToken(UnfinishedKind(isEndTag), start, text.Length, name, IsComplete: false);
    }

    private static XmlTokenKind UnfinishedKind(bool isEndTag) =>
        isEndTag ? XmlTokenKind.EndTag : XmlTokenKind.StartTag;

    private static XmlToken ReadUntil(
        string text,
        int start,
        int searchStart,
        string terminator,
        XmlTokenKind kind
    )
    {
        int terminatorStart = text.IndexOf(terminator, Math.Min(searchStart, text.Length), StringComparison.Ordinal);
        return terminatorStart < 0
            ? new XmlToken(kind, start, text.Length, IsComplete: false)
            : new XmlToken(kind, start, terminatorStart + terminator.Length);
    }

    private static bool StartsWith(string text, int offset, string expected) =>
        string.CompareOrdinal(text, offset, expected, 0, expected.Length) == 0;

    [GeneratedRegex("""(?<=\s)(?<name>[^\s="'<>/]+)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""")]
    private static partial Regex Attribute();
}
