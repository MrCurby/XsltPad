using System.Text.RegularExpressions;

namespace XsltPad.Editing;

public enum ReferenceKind
{
    Variable,
    Function,
    Template,
    TemplateParameter,
    Key,
    AttributeSet,
    File,
}

/// <summary>A place in a stylesheet that uses something defined elsewhere.</summary>
/// <param name="Offset">Where the name starts.</param>
/// <param name="ArgumentCount">Only for functions, which may exist with different numbers of parameters.</param>
public sealed record Reference(ReferenceKind Kind, string Name, int Offset, int ArgumentCount = 0);

/// <param name="FilePath">Null for a stylesheet that was not saved yet.</param>
public sealed record Definition(string? FilePath, int Offset);

/// <summary>Finds where the variables, functions, templates and so on of a stylesheet are defined.</summary>
/// <param name="readStylesheet">Gives the text of a file, or null when it cannot be read.</param>
/// <param name="openStylesheets">
/// Paths of stylesheets that may include the one with the reference and define what it uses.
/// </param>
public sealed partial class DefinitionFinder(
    Func<string, string?> readStylesheet,
    IReadOnlyCollection<string> openStylesheets
)
{
    public static Reference? ReferenceAt(string stylesheet, int offset)
    {
        Element? element = new StylesheetFile(null, stylesheet).ElementAt(offset);
        if (element?.AttributeAt(offset) is not { } attribute)
        {
            return null;
        }

        Reference NameReference(ReferenceKind kind) => new(kind, attribute.Value, attribute.ValueStart);
        return (element.Tag.Name, attribute.Name) switch
        {
            ("xsl:include" or "xsl:import", "href") => NameReference(ReferenceKind.File),
            ("xsl:call-template", "name") => NameReference(ReferenceKind.Template),
            ("xsl:with-param", "name") when element.Parent?.Tag.Name == "xsl:call-template" => NameReference(
                ReferenceKind.TemplateParameter
            ),
            (_, "use-attribute-sets" or "xsl:use-attribute-sets") => WordAt(attribute, offset) is { Length: > 0 } word
                ? new Reference(ReferenceKind.AttributeSet, word.Value, attribute.ValueStart + word.Index)
                : null,
            _ => IsInExpression(element, attribute, offset) ? ReferenceInExpression(attribute, offset) : null,
        };
    }

    public Definition? Find(string stylesheet, string? filePath, Reference reference)
    {
        var file = new StylesheetFile(filePath, stylesheet);
        Element element = file.ElementAt(reference.Offset)!;
        if (reference.Kind == ReferenceKind.File)
        {
            return file.Resolve(reference.Name) is { } path && readStylesheet(path) is not null
                ? new Definition(path, 0)
                : null;
        }

        if (reference.Kind == ReferenceKind.Variable && FindLocalVariable(element, reference) is { } localOffset)
        {
            return new Definition(filePath, localOffset);
        }

        string name = element.ExpandName(reference.Name);
        return reference.Kind switch
        {
            ReferenceKind.Variable => FindGlobal(file, name, "xsl:variable", "xsl:param"),
            ReferenceKind.Template => FindGlobal(file, name, "xsl:template"),
            ReferenceKind.Key => FindGlobal(file, name, "xsl:key"),
            ReferenceKind.AttributeSet => FindGlobal(file, name, "xsl:attribute-set"),
            ReferenceKind.Function => FindFunction(file, name, reference.ArgumentCount),
            _ => FindTemplateParameter(file, element, name),
        };
    }

    private Definition? FindGlobal(StylesheetFile file, string name, params string[] elementNames) =>
        GlobalElements(file, name, elementNames).FirstOrDefault()?.ToDefinition();

    private Definition? FindFunction(StylesheetFile file, string name, int argumentCount)
    {
        List<Element> functions = GlobalElements(file, name, "xsl:function").ToList();
        Element? function = functions.Find(function =>
            function.Children.Count(child => child.Tag.Name == "xsl:param") == argumentCount
        );
        return (function ?? functions.FirstOrDefault())?.ToDefinition();
    }

    private Definition? FindTemplateParameter(StylesheetFile file, Element withParameter, string name)
    {
        Element call = withParameter.Parent!;
        string templateName = call.ExpandName(call.AttributeValue("name") ?? "");
        return GlobalElements(file, templateName, "xsl:template")
            .SelectMany(template => template.Children)
            .FirstOrDefault(child => child.Tag.Name == "xsl:param" && child.IsNamed(name))
            ?.ToDefinition();
    }

    private IEnumerable<Element> GlobalElements(StylesheetFile file, string name, params string[] elementNames) =>
        WithIncludedFiles(file, [])
            .Concat(FilesIncluding(file))
            .SelectMany(reachableFile => reachableFile.GlobalElements)
            .Where(element => elementNames.Contains(element.Tag.Name) && element.IsNamed(name));

    /// <summary>Everything that belongs to the open stylesheets of which the file is a part.</summary>
    private IEnumerable<StylesheetFile> FilesIncluding(StylesheetFile file)
    {
        foreach (string path in openStylesheets.Where(path => !IsSamePath(path, file.Path)))
        {
            if (readStylesheet(path) is { } text)
            {
                List<StylesheetFile> files = WithIncludedFiles(new StylesheetFile(path, text), []).ToList();
                if (files.Exists(part => IsSamePath(part.Path, file.Path)))
                {
                    foreach (StylesheetFile part in files)
                    {
                        yield return part;
                    }
                }
            }
        }
    }

    private IEnumerable<StylesheetFile> WithIncludedFiles(StylesheetFile file, List<string> visitedPaths)
    {
        if (file.Path is not null)
        {
            visitedPaths.Add(file.Path);
        }

        yield return file;
        // What is imported last wins.
        foreach (
            Element inclusion in file.GlobalElements.Where(element =>
                element.Tag.Name is "xsl:include" or "xsl:import"
            ).Reverse()
        )
        {
            if (
                file.Resolve(inclusion.AttributeValue("href") ?? "") is { } path
                && !visitedPaths.Exists(visitedPath => IsSamePath(visitedPath, path))
                && readStylesheet(path) is { } text
            )
            {
                foreach (StylesheetFile includedFile in WithIncludedFiles(new StylesheetFile(path, text), visitedPaths))
                {
                    yield return includedFile;
                }
            }
        }
    }

    private static bool IsSamePath(string? path, string? otherPath) =>
        path is not null && path.Equals(otherPath, StringComparison.OrdinalIgnoreCase);

    /// <returns>The offset of the name where a variable is defined that only exists around the reference.</returns>
    private static int? FindLocalVariable(Element element, Reference reference)
    {
        XmlAttribute attribute = element.AttributeAt(reference.Offset)!.Value;
        string before = attribute.Value[..(reference.Offset - attribute.ValueStart)];
        // "for $name in ...", "some $name in ..."
        Match? binding = LoopVariable().Matches(before).LastOrDefault(match => match.Groups["name"].Value == reference.Name);
        if (binding is not null)
        {
            return attribute.ValueStart + binding.Groups["name"].Index;
        }

        string name = element.ExpandName(reference.Name);
        for (Element inner = element; inner.Parent is { Parent: not null } parent; inner = parent)
        {
            Element? variable = parent
                .Children.TakeWhile(sibling => sibling != inner)
                .LastOrDefault(sibling => sibling.Tag.Name is "xsl:variable" or "xsl:param" && sibling.IsNamed(name));
            if (variable is not null)
            {
                return variable.ToDefinition().Offset;
            }
        }

        return null;
    }

    private static bool IsInExpression(Element element, XmlAttribute attribute, int offset)
    {
        if (element.Tag.Name.StartsWith("xsl:") && XsltVocabulary.ExpressionAttributes.Contains(attribute.Name))
        {
            return true;
        }

        string before = attribute.Value[..(offset - attribute.ValueStart)];
        return before.LastIndexOf('{') > before.LastIndexOf('}');
    }

    private static Reference? ReferenceInExpression(XmlAttribute attribute, int offset)
    {
        string expression = attribute.Value;
        Capture word = WordAt(attribute, offset);
        string before = expression[..word.Index];
        string after = expression[(word.Index + word.Length)..];
        Reference WordReference(ReferenceKind kind, int argumentCount = 0) =>
            new(kind, word.Value, attribute.ValueStart + word.Index, argumentCount);

        if (word.Length == 0)
        {
            return null;
        }

        if (IsInLiteral(before))
        {
            return KeyLiteral().IsMatch(before) ? WordReference(ReferenceKind.Key) : null;
        }

        if (before.EndsWith('$'))
        {
            // In "for $name in ..." the name is defined, not used.
            return LoopVariable().IsMatch("$" + word.Value + after) && LoopVariableEnd().IsMatch(after)
                ? null
                : WordReference(ReferenceKind.Variable);
        }

        // The functions without a prefix are built in.
        bool isFunction = word.Value.Contains(':') && !word.Value.Contains("::") && after.TrimStart().StartsWith('(');
        return isFunction ? WordReference(ReferenceKind.Function, CountArguments(after)) : null;
    }

    private static Capture WordAt(XmlAttribute attribute, int offset)
    {
        int position = offset - attribute.ValueStart;
        // On the dollar sign, the variable behind it is meant.
        if (position < attribute.Value.Length && attribute.Value[position] == '$')
        {
            position++;
        }

        return Word().Matches(attribute.Value).FirstOrDefault(word =>
            word.Index <= position && position <= word.Index + word.Length
        ) ?? Match.Empty;
    }

    private static bool IsInLiteral(string expressionBefore)
    {
        char quote = '\0';
        foreach (char character in expressionBefore.Where(character => character is '"' or '\''))
        {
            if (quote == '\0')
            {
                quote = character;
            }
            else if (quote == character)
            {
                quote = '\0';
            }
        }

        return quote != '\0';
    }

    /// <param name="call">Starts with the bracket behind the name of the function.</param>
    private static int CountArguments(string call)
    {
        string arguments = Literal().Replace(call.TrimStart()[1..], "literal");
        int depth = 0;
        int commas = 0;
        bool isEmpty = true;
        foreach (char character in arguments)
        {
            if (character is ')' or ']' && depth-- == 0)
            {
                break;
            }

            isEmpty &= char.IsWhiteSpace(character);
            if (character is '(' or '[')
            {
                depth++;
            }
            else if (character == ',' && depth == 0)
            {
                commas++;
            }
        }

        return isEmpty ? 0 : commas + 1;
    }

    [GeneratedRegex("""[\w\-.:]+""")]
    private static partial Regex Word();

    [GeneratedRegex("""\$(?<name>[\w\-.:]+)\s+in\b""")]
    private static partial Regex LoopVariable();

    [GeneratedRegex("""^\s+in\b""")]
    private static partial Regex LoopVariableEnd();

    [GeneratedRegex("""(?<![\w\-.:])key\s*\(\s*["']$""")]
    private static partial Regex KeyLiteral();

    [GeneratedRegex(""" "[^"]*"|'[^']*' """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Literal();

    private sealed class StylesheetFile
    {
        private readonly List<Element> elements = [];

        public StylesheetFile(string? path, string text)
        {
            Path = path;
            Text = text;
            var openElements = new List<Element>();
            foreach (XmlToken token in XmlScanner.Scan(text))
            {
                if (token.Kind is XmlTokenKind.StartTag or XmlTokenKind.EmptyElementTag)
                {
                    Element? parent = openElements.LastOrDefault();
                    var element = new Element(this, token, parent);
                    elements.Add(element);
                    parent?.Children.Add(element);
                    if (token.Kind == XmlTokenKind.StartTag)
                    {
                        openElements.Add(element);
                    }
                }
                else if (token.Kind == XmlTokenKind.EndTag)
                {
                    int index = openElements.FindLastIndex(element => element.Tag.Name == token.Name);
                    if (index >= 0)
                    {
                        openElements.RemoveRange(index, openElements.Count - index);
                    }
                }
            }
        }

        public string? Path { get; }

        public string Text { get; }

        public IEnumerable<Element> GlobalElements => elements.FirstOrDefault()?.Children ?? [];

        public Element? ElementAt(int offset) =>
            elements.Find(element => element.Tag.Start < offset && offset < element.Tag.End);

        /// <returns>The path of a file that is given relative to this one, or null.</returns>
        public string? Resolve(string reference) =>
            Path is not null
            && Uri.TryCreate(new Uri(Path), reference, out Uri? address)
            && address.IsFile
                ? address.LocalPath
                : null;
    }

    private sealed class Element(StylesheetFile file, XmlToken tag, Element? parent)
    {
        private List<XmlAttribute>? attributes;

        public XmlToken Tag => tag;

        public Element? Parent => parent;

        public List<Element> Children { get; } = [];

        private List<XmlAttribute> Attributes =>
            attributes ??= XmlScanner.Attributes(file.Text[tag.Start..tag.End], tag.Start).ToList();

        public string? AttributeValue(string name) =>
            Attributes.Where(attribute => attribute.Name == name).Select(attribute => attribute.Value).FirstOrDefault();

        public XmlAttribute? AttributeAt(int offset) =>
            Attributes
                .Where(attribute =>
                    attribute.ValueStart <= offset && offset <= attribute.ValueStart + attribute.Value.Length
                )
                .Select(attribute => (XmlAttribute?)attribute)
                .FirstOrDefault();

        /// <summary>With the namespace instead of the prefix, which may differ from file to file.</summary>
        public string ExpandName(string name)
        {
            string[] parts = name.Trim().Split(':', 2);
            if (parts.Length == 1)
            {
                return parts[0];
            }

            for (Element? element = this; element is not null; element = element.Parent)
            {
                if (element.AttributeValue("xmlns:" + parts[0]) is { } namespaceName)
                {
                    return $"{{{namespaceName}}}{parts[1]}";
                }
            }

            return name;
        }

        public bool IsNamed(string expandedName) =>
            AttributeValue("name") is { } name && ExpandName(name) == expandedName;

        public Definition ToDefinition() =>
            new(file.Path, Attributes.First(attribute => attribute.Name == "name").ValueStart);
    }
}
