using System.Xml;
using System.Xml.Linq;

namespace XsltPad.Transformation;

/// <param name="Name">With namespace as {namespace}name, the way Saxon expects it.</param>
/// <param name="Hint">What applies when no value is given.</param>
public sealed record StylesheetParameter(string Name, string DisplayName, string Hint);

/// <summary>Reads things from a stylesheet that the editor needs to know before running it.</summary>
public static class StylesheetInspector
{
    private static readonly XNamespace Xslt = "http://www.w3.org/1999/XSL/Transform";

    /// <returns>The global parameters, or null while the stylesheet is not well-formed.</returns>
    public static IReadOnlyList<StylesheetParameter>? FindParameters(string stylesheet) =>
        ReadRoot(stylesheet)
            ?.Elements(Xslt + "param")
            .Where(parameter => !string.IsNullOrWhiteSpace((string?)parameter.Attribute("name")))
            .Select(ToParameter)
            .ToList();

    /// <returns>The prefixes that the root elements of the given documents declare.</returns>
    public static Dictionary<string, string> FindNamespaces(params string[] documents)
    {
        var namespaces = new Dictionary<string, string>();
        foreach (string document in documents)
        {
            IEnumerable<XAttribute> declarations =
                ReadRoot(document)?.Attributes().Where(attribute => attribute.IsNamespaceDeclaration) ?? [];
            foreach (XAttribute declaration in declarations.Where(declaration => declaration.Name != "xmlns"))
            {
                namespaces.TryAdd(declaration.Name.LocalName, declaration.Value);
            }
        }

        return namespaces;
    }

    /// <returns>The namespace that names without a prefix have in XPath expressions.</returns>
    public static string FindXPathDefaultNamespace(string stylesheet) =>
        (string?)ReadRoot(stylesheet)?.Attribute("xpath-default-namespace") ?? "";

    /// <returns>The usual extension of files with the output of the stylesheet, without the dot.</returns>
    public static string FindOutputExtension(string stylesheet) =>
        ReadRoot(stylesheet)
            ?.Elements(Xslt + "output")
            .Select(output => (string?)output.Attribute("method"))
            .LastOrDefault(method => method is not null) switch
        {
            "html" or "xhtml" => "html",
            "text" => "txt",
            _ => "xml",
        };

    private static StylesheetParameter ToParameter(XElement parameter)
    {
        string displayName = ((string)parameter.Attribute("name")!).Trim();
        string[] nameParts = displayName.Split(':', 2);
        XNamespace? prefixNamespace =
            nameParts.Length == 2 ? parameter.GetNamespaceOfPrefix(nameParts[0]) : XNamespace.None;
        string name = prefixNamespace is null ? displayName : (prefixNamespace + nameParts[^1]).ToString();
        bool isRequired = (string?)parameter.Attribute("required") is "yes" or "true" or "1";
        string hint = isRequired
            ? "required"
            : $"default: {(string?)parameter.Attribute("select") ?? parameter.Value.Trim()}";
        return new StylesheetParameter(name, displayName, hint);
    }

    private static XElement? ReadRoot(string document)
    {
        try
        {
            using XmlReader reader = XmlReader.Create(
                new StringReader(document),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null }
            );
            return XElement.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
