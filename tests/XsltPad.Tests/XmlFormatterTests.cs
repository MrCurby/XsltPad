using Xunit;
using XsltPad.Editing;

namespace XsltPad.Tests;

public sealed class XmlFormatterTests
{
    [Fact]
    public void IndentsElementsAndKeepsOneBlankLine()
    {
        Assert.Equal(
            "<?xml version=\"1.0\"?>\n<a>\n  <!-- note -->\n  <b c=\"1 > 0\"/>\n\n  <d></d>\n</a>\n",
            XmlFormatter.Format("<?xml version=\"1.0\"?><a><!-- note --><b c=\"1 > 0\"/>\n\n\n\n<d></d></a>")
        );
    }

    [Theory]
    [InlineData("<a>\n  <p>one <b>two</b> <i>three</i></p>\n</a>\n")]
    [InlineData("<a>\n  <xsl:text> </xsl:text>\n</a>\n")]
    [InlineData("<a>\n  <b xml:space=\"preserve\"> <c/> </b>\n</a>\n")]
    [InlineData("<a>\n  <b><![CDATA[ x ]]> <c/></b>\n  <d>&#160;</d>\n</a>\n")]
    [InlineData("<!DOCTYPE a [<!ENTITY b \"c\">]>\n<a>\n  <b/>\n</a>\n")]
    public void LeavesWhiteSpaceThatMatters(string formatted)
    {
        Assert.Equal(formatted, XmlFormatter.Format(formatted));
    }

    [Fact]
    public void ExampleIsAlreadyFormatted()
    {
        string example = EmbeddedFile.ReadText("example.xml");
        Assert.Equal(example, XmlFormatter.Format(example));
    }
}
