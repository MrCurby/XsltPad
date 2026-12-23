using System.Text.RegularExpressions;

namespace XsltPad.Editing;

/// <param name="Label">Shown in the list and compared with what is typed.</param>
/// <param name="Insertion">Text that replaces what is typed.</param>
/// <param name="CaretFromEnd">How many characters before the end of the insertion the caret goes.</param>
public sealed record CompletionProposal(string Label, string Insertion, int CaretFromEnd = 0);

/// <param name="Start">Offset of the first character that a proposal replaces.</param>
public sealed record CompletionProposals(int Start, IReadOnlyList<CompletionProposal> Proposals);

/// <summary>Finds out what fits at the caret of an XML document or an XSLT stylesheet.</summary>
public static partial class XmlCompletion
{
    /// <param name="inputDocument">Its element and attribute names are offered in expressions.</param>
    public static CompletionProposals ProposalsAt(
        string text,
        int caret,
        bool isStylesheet,
        string inputDocument = ""
    )
    {
        List<XmlToken> tokensBefore = XmlScanner.Scan(text[..caret]);
        int wordStart = caret;
        while (wordStart > 0 && XmlScanner.IsNameCharacter(text[wordStart - 1]))
        {
            wordStart--;
        }

        IEnumerable<CompletionProposal> proposals = [];
        if (tokensBefore.Count > 0 && tokensBefore[^1] is { IsComplete: false } unfinished)
        {
            if (unfinished.Kind == XmlTokenKind.EndTag)
            {
                proposals = XmlScanner
                    .OpenElements(tokensBefore)
                    .TakeLast(1)
                    .Select(element => new CompletionProposal(element.Name, element.Name + ">"));
            }
            else if (unfinished.Kind == XmlTokenKind.StartTag && wordStart == unfinished.Start + 1)
            {
                proposals = ElementNames(text, tokensBefore, isStylesheet, wordStart, caret);
            }
            else if (unfinished.Kind == XmlTokenKind.StartTag)
            {
                proposals = InsideStartTag(text, unfinished, text[unfinished.Start..caret], isStylesheet, inputDocument, wordStart);
            }
        }

        return new CompletionProposals(wordStart, proposals.ToList());
    }

    /// <returns>The end tag to insert after a start tag that was just finished with '>', or null.</returns>
    public static string? MissingEndTag(string text, int caret)
    {
        List<XmlToken> tokens = XmlScanner.Scan(text);
        XmlToken finished = tokens.FirstOrDefault(token => token.End == caret && token.IsComplete);
        if (finished.Kind != XmlTokenKind.StartTag || finished.Name.Length == 0)
        {
            return null;
        }

        int startTags = tokens.Count(token => token.Kind == XmlTokenKind.StartTag && token.Name == finished.Name);
        int endTags = tokens.Count(token => token.Kind == XmlTokenKind.EndTag && token.Name == finished.Name);
        return startTags > endTags ? $"</{finished.Name}>" : null;
    }

    /// <summary>Whether the caret is between the quotes of an attribute.</summary>
    public static bool IsInAttributeValue(string text, int caret) =>
        XmlScanner.Scan(text[..caret]) is [.., { Kind: XmlTokenKind.StartTag, IsComplete: false } tag]
        && UnfinishedAttribute().IsMatch(text[tag.Start..caret]);

    private static IEnumerable<CompletionProposal> ElementNames(
        string text,
        List<XmlToken> tokensBefore,
        bool isStylesheet,
        int wordStart,
        int caret
    )
    {
        IEnumerable<CompletionProposal> endTag = XmlScanner
            .OpenElements(tokensBefore)
            .TakeLast(1)
            .Select(element => new CompletionProposal("/" + element.Name, $"/{element.Name}>"));
        IEnumerable<string> usedNames = XmlScanner
            .Scan(text)
            // Without the name that is being typed right now.
            .Where(token =>
                token.Kind is XmlTokenKind.StartTag or XmlTokenKind.EmptyElementTag
                && !(token.Start + 1 == wordStart && caret > wordStart)
            )
            .Select(token => token.Name)
            .Where(name => name.Length > 0 && !(isStylesheet && name.StartsWith("xsl:")));
        IEnumerable<string> xsltNames = isStylesheet ? XsltVocabulary.Elements.Keys : [];
        return xsltNames
            .Concat(usedNames.Distinct().Order(StringComparer.Ordinal))
            .Select(name => ElementProposal(name, isInsideTag: IsTagFinished(text, caret)))
            .Concat(endTag);
    }

    /// <summary>Whether the tag that contains the caret already has its end.</summary>
    private static bool IsTagFinished(string text, int caret)
    {
        int nextBracket = text.IndexOfAny(['<', '>'], caret);
        return nextBracket >= 0 && text[nextBracket] == '>';
    }

    /// <summary>XSLT elements come with their main attributes and their end.</summary>
    private static CompletionProposal ElementProposal(string name, bool isInsideTag)
    {
        if (isInsideTag || !XsltVocabulary.Elements.ContainsKey(name) || name is "xsl:stylesheet" or "xsl:transform")
        {
            return new CompletionProposal(name, name);
        }

        string[] attributes = XsltVocabulary.MainAttributes.GetValueOrDefault(name, []);
        string startTag = name + string.Concat(attributes.Select(attribute => $" {attribute}=\"\""));
        string ending = XsltVocabulary.EmptyElements.Contains(name) ? "/>" : $"></{name}>";
        // The caret goes into the first attribute, or between the tags when there is none.
        int caretPosition =
            attributes.Length > 0 ? startTag.IndexOf('"') + 1
            : ending == "/>" ? startTag.Length + ending.Length
            : startTag.Length + 1;
        string insertion = startTag + ending;
        return new CompletionProposal(name, insertion, insertion.Length - caretPosition);
    }

    /// <summary>
    /// Where Tab goes from the end of an attribute value: to the next empty value of the tag, else
    /// behind the tag.
    /// </summary>
    /// <returns>The new caret offset, or null when the caret is not at the end of a value.</returns>
    public static int? NextFieldAfter(string text, int caret)
    {
        if (caret >= text.Length || text[caret] is not ('"' or '\'') || !IsInAttributeValue(text, caret))
        {
            return null;
        }

        XmlToken tag = XmlScanner.Scan(text).First(token => token.End > caret);
        int emptyValue = text.IndexOf("=\"\"", caret + 1, tag.End - caret - 1, StringComparison.Ordinal);
        return emptyValue >= 0 ? emptyValue + 2 : tag.End;
    }

    private static IEnumerable<CompletionProposal> InsideStartTag(
        string text,
        XmlToken tag,
        string tagText,
        bool isStylesheet,
        string inputDocument,
        int wordStart
    )
    {
        Match unfinishedAttribute = UnfinishedAttribute().Match(tagText);
        if (!unfinishedAttribute.Success)
        {
            HashSet<string> usedAttributes = [.. AttributeName().Matches(tagText).Select(match => match.Groups["name"].Value)];
            return AttributeNames(text, tag, isStylesheet)
                .Where(name => !usedAttributes.Contains(name))
                .Select(name => new CompletionProposal(name, name + "=\"\"", CaretFromEnd: 1));
        }

        if (!isStylesheet)
        {
            return [];
        }

        string attribute = unfinishedAttribute.Groups["name"].Value;
        string value = unfinishedAttribute.Groups["value"].Value;
        if (tag.Name == "xsl:call-template" && attribute == "name")
        {
            return Names(TemplateName().Matches(text));
        }

        bool isExpression = tag.Name.StartsWith("xsl:")
            ? XsltVocabulary.ExpressionAttributes.Contains(attribute)
            : value.LastIndexOf('{') > value.LastIndexOf('}');
        if (!isExpression)
        {
            return [];
        }

        if (wordStart > 0 && text[wordStart - 1] == '$')
        {
            return Names(VariableName().Matches(text));
        }

        bool isAttribute = wordStart > 0 && text[wordStart - 1] == '@';
        IEnumerable<CompletionProposal> inputNames = InputNames(inputDocument, isAttribute)
            .Select(name => new CompletionProposal(name, name));
        if (isAttribute)
        {
            return inputNames;
        }

        return inputNames
            .Concat(
                XsltVocabulary.Functions.Select(name => new CompletionProposal(
                    name,
                    name + "()",
                    CaretFromEnd: 1
                ))
            )
            .Concat(
                FunctionName()
                    .Matches(text)
                    .Select(match => match.Groups["name"].Value)
                    .Distinct()
                    .Select(name => new CompletionProposal(name, name + "()", CaretFromEnd: 1))
            );
    }

    private static IEnumerable<string> InputNames(string inputDocument, bool isAttribute)
    {
        IEnumerable<XmlToken> tags = XmlScanner
            .Scan(inputDocument)
            .Where(token => token.Kind is XmlTokenKind.StartTag or XmlTokenKind.EmptyElementTag);
        IEnumerable<string> names = isAttribute
            ? tags.SelectMany(tag => AttributeName().Matches(inputDocument[tag.Start..tag.End]))
                .Select(match => match.Groups["name"].Value)
                .Where(name => !name.StartsWith("xmlns"))
            : tags.Select(tag => tag.Name);
        return names.Distinct().Order(StringComparer.Ordinal);
    }

    private static IEnumerable<string> AttributeNames(string text, XmlToken tag, bool isStylesheet)
    {
        if (isStylesheet && XsltVocabulary.Elements.TryGetValue(tag.Name, out string[]? xsltAttributes))
        {
            return xsltAttributes.Concat(XsltVocabulary.CommonAttributes);
        }

        // Attributes that other elements of the same name have.
        return XmlScanner
            .Scan(text)
            .Where(token => token.Name == tag.Name && token.Start != tag.Start && token.Kind != XmlTokenKind.EndTag)
            .SelectMany(token => AttributeName().Matches(text[token.Start..token.End]))
            .Select(match => match.Groups["name"].Value)
            .Distinct()
            .Order(StringComparer.Ordinal);
    }

    private static IEnumerable<CompletionProposal> Names(MatchCollection matches) =>
        matches
            .Select(match => match.Groups["name"].Value)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(name => new CompletionProposal(name, name));

    // The tag text up to the caret ends inside of a quoted value.
    [GeneratedRegex(
        """^<[^\s"'>]*(?:\s+[^\s=]+\s*=\s*(?:"[^"]*"|'[^']*'))*\s+(?<name>[^\s=]+)\s*=\s*(?:"(?<value>[^"]*)|'(?<value>[^']*))$"""
    )]
    private static partial Regex UnfinishedAttribute();

    [GeneratedRegex("""(?<=\s)(?<name>[^\s="'<>/]+)\s*=\s*(?:"[^"]*"|'[^']*')""")]
    private static partial Regex AttributeName();

    [GeneratedRegex("""<xsl:template\s[^>]*?\bname\s*=\s*["'](?<name>[^"']+)["']""")]
    private static partial Regex TemplateName();

    [GeneratedRegex("""<xsl:(?:variable|param)\s[^>]*?\bname\s*=\s*["'](?<name>[^"']+)["']""")]
    private static partial Regex VariableName();

    [GeneratedRegex("""<xsl:function\s[^>]*?\bname\s*=\s*["'](?<name>[^"']+)["']""")]
    private static partial Regex FunctionName();
}
