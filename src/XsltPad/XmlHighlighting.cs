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
        ("Comment", "#5C7A4A", "#86A873"),
        ("Declaration", "#72848A", "#7F949C"),
        ("CharacterData", "#5A6C72", "#B0C0C6"),
        ("Element", "#1C5FA5", "#7FB9EE"),
        ("XsltElement", "#8A2F86", "#E09BDC"),
        ("AttributeName", "#9A4B0C", "#E6A878"),
        ("AttributeValue", "#23714C", "#98CF9F"),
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
