using System.Text.Json.Serialization;
using System.Xml;
using Avalonia.Media;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace XsltPad;

/// <summary>The choices for the colors of the text in the editors.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EditorColors>))]
public enum EditorColors
{
    /// <summary>Soft colors that are easy on the eyes; every one still has a contrast of 4.5 to 1.</summary>
    Calm,
    Colorful,

    /// <summary>The highest contrast.</summary>
    Strong,
}

/// <summary>Syntax highlighting for XML in which XSLT elements stand out.</summary>
public static class XmlHighlighting
{
    private static readonly Dictionary<(EditorColors Colors, bool IsDark), Palette> Palettes = new()
    {
        [(EditorColors.Calm, false)] = new()
        {
            Text = "#3B4B52",
            Comment = "#5E7164",
            Declaration = "#627076",
            CharacterData = "#566870",
            Element = "#446A90",
            XsltElement = "#7B5087",
            AttributeName = "#616F75",
            AttributeValue = "#2C755E",
            Entity = "#A04A5E",
        },
        [(EditorColors.Calm, true)] = new()
        {
            Text = "#E5EEF0",
            Comment = "#86A873",
            Declaration = "#7F949C",
            CharacterData = "#B0C0C6",
            Element = "#7FB9EE",
            XsltElement = "#E09BDC",
            AttributeName = "#E6A878",
            AttributeValue = "#98CF9F",
            Entity = "#F08DA0",
            HasBoldXslt = true,
        },
        [(EditorColors.Colorful, false)] = new()
        {
            Text = "#17262B",
            Comment = "#577445",
            Declaration = "#5F7076",
            CharacterData = "#5A6C72",
            Element = "#1C5FA5",
            XsltElement = "#8A2F86",
            AttributeName = "#9A4B0C",
            AttributeValue = "#23714C",
            Entity = "#B00040",
            HasBoldXslt = true,
        },
        [(EditorColors.Colorful, true)] = new()
        {
            Text = "#F0F6F7",
            Comment = "#8FC172",
            Declaration = "#8AA3AD",
            CharacterData = "#B8CBD2",
            Element = "#5CB3FF",
            XsltElement = "#F58BEF",
            AttributeName = "#FFA45C",
            AttributeValue = "#7FE08C",
            Entity = "#FF7D96",
            HasBoldXslt = true,
        },
        [(EditorColors.Strong, false)] = new()
        {
            Text = "#000000",
            Comment = "#33521F",
            Declaration = "#3A484D",
            CharacterData = "#2C3A3F",
            Element = "#00397A",
            XsltElement = "#5E0A5B",
            AttributeName = "#6B2D00",
            AttributeValue = "#00482A",
            Entity = "#7D002D",
            HasBoldXslt = true,
        },
        [(EditorColors.Strong, true)] = new()
        {
            Text = "#FFFFFF",
            Comment = "#B9DDA6",
            Declaration = "#C0D0D6",
            CharacterData = "#DCE8EC",
            Element = "#ABD6FF",
            XsltElement = "#FFC2FC",
            AttributeName = "#FFD0A8",
            AttributeValue = "#BDF2C4",
            Entity = "#FFBCC8",
            HasBoldXslt = true,
        },
    };

    private static readonly Dictionary<Palette, IHighlightingDefinition> Definitions = [];

    /// <summary>For the text between the tags.</summary>
    public static IBrush TextBrush(EditorColors colors, bool isDark) =>
        new SolidColorBrush(Color.Parse(Palettes[(colors, isDark)].Text));

    public static IHighlightingDefinition Definition(EditorColors colors, bool isDark)
    {
        Palette palette = Palettes[(colors, isDark)];
        if (!Definitions.TryGetValue(palette, out IHighlightingDefinition? definition))
        {
            definition = Load(palette);
            Definitions.Add(palette, definition);
        }

        return definition;
    }

    private static IHighlightingDefinition Load(Palette palette)
    {
        using XmlReader reader = XmlReader.Create(EmbeddedFile.Open("XmlHighlighting.xshd"));
        IHighlightingDefinition definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        foreach (
            var (name, color) in new[]
            {
                (nameof(Palette.Comment), palette.Comment),
                (nameof(Palette.Declaration), palette.Declaration),
                (nameof(Palette.CharacterData), palette.CharacterData),
                (nameof(Palette.Element), palette.Element),
                (nameof(Palette.XsltElement), palette.XsltElement),
                (nameof(Palette.AttributeName), palette.AttributeName),
                (nameof(Palette.AttributeValue), palette.AttributeValue),
                (nameof(Palette.Entity), palette.Entity),
            }
        )
        {
            definition.GetNamedColor(name).Foreground = new SimpleHighlightingBrush(Color.Parse(color));
        }

        definition.GetNamedColor(nameof(Palette.XsltElement)).FontWeight = palette.HasBoldXslt
            ? FontWeight.Bold
            : FontWeight.Normal;
        return definition;
    }

    private sealed record Palette
    {
        public required string Text { get; init; }

        public required string Comment { get; init; }

        public required string Declaration { get; init; }

        public required string CharacterData { get; init; }

        public required string Element { get; init; }

        public required string XsltElement { get; init; }

        public required string AttributeName { get; init; }

        public required string AttributeValue { get; init; }

        public required string Entity { get; init; }

        public bool HasBoldXslt { get; init; }
    }
}
