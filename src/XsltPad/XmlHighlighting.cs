using System.Xml;
using Avalonia.Media;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace XsltPad;

/// <summary>Syntax highlighting for XML in which XSLT elements stand out.</summary>
public static class XmlHighlighting
{
    private static readonly (string Name, string LightColor, string DarkColor)[] Palette =
    [
        ("Comment", "#4F7A28", "#7FA860"),
        ("Declaration", "#6B6B6B", "#9A9A9A"),
        ("CharacterData", "#6B6B6B", "#B5B5B5"),
        ("Element", "#1F5FA8", "#6CB2F0"),
        ("XsltElement", "#7A3E9D", "#C792EA"),
        ("AttributeName", "#A04A00", "#E0A36A"),
        ("AttributeValue", "#1E7145", "#9BCB8C"),
        ("Entity", "#B00040", "#F08DA0"),
    ];

    public static IHighlightingDefinition Light { get; } = Load(useDarkColors: false);

    public static IHighlightingDefinition Dark { get; } = Load(useDarkColors: true);

    private static IHighlightingDefinition Load(bool useDarkColors)
    {
        using XmlReader reader = XmlReader.Create(EmbeddedFile.Open("XmlHighlighting.xshd"));
        IHighlightingDefinition definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        foreach (var (name, lightColor, darkColor) in Palette)
        {
            definition.GetNamedColor(name).Foreground = new SimpleHighlightingBrush(
                Color.Parse(useDarkColors ? darkColor : lightColor)
            );
        }

        return definition;
    }
}
