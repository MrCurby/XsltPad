using XsltPad.Editing;
using Xunit;

namespace XsltPad.Tests;

public class XmlScannerTests
{
    [Theory]
    [InlineData("<a><b>text</b><c/></a>", "b a")]
    [InlineData("<a><a></a></a>", "a a")]
    [InlineData("<a><!-- <b></b> --><c x='</a>'></c></a>", "c a")]
    [InlineData("<a><b></a>", "a")]
    [InlineData("<a></b></a>", "a")]
    [InlineData("<a><b></b>", "b")]
    public void FindsElementsInTheOrderInWhichTheyEnd(string text, string expectedNames)
    {
        List<XmlElementTags> elements = XmlScanner.Elements(XmlScanner.Scan(text));

        Assert.Equal(expectedNames, string.Join(' ', elements.Select(element => element.StartTag.Name)));
        Assert.All(elements, element => Assert.Equal(element.StartTag.Name, element.EndTag.Name));
    }

    [Fact]
    public void PairsNestedElementsOfTheSameName()
    {
        List<XmlElementTags> elements = XmlScanner.Elements(XmlScanner.Scan("<a><a></a></a>"));

        Assert.Equal((3, 6), (elements[0].StartTag.Start, elements[0].EndTag.Start));
        Assert.Equal((0, 10), (elements[1].StartTag.Start, elements[1].EndTag.Start));
    }
}
