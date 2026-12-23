using Xunit;
using XsltPad.Editing;

namespace XsltPad.Tests;

public sealed class XmlCompletionTests
{
    // The caret is where the | is.
    [Theory]
    [InlineData("<xsl:stylesheet><xsl:va|", "xsl:value-of")]
    [InlineData("<xsl:stylesheet><|</xsl:stylesheet>", "/xsl:stylesheet")]
    [InlineData("<a><b></|", "b")]
    [InlineData("<xsl:for-each |/>", "select")]
    [InlineData("<xsl:if test=\"cou|\"/>", "count")]
    [InlineData("<xsl:param name=\"size\"/><xsl:if test=\"$|\"/>", "size")]
    [InlineData("<xsl:template name=\"row\"/><xsl:call-template name=\"|\"/>", "row")]
    [InlineData("<a b=\"{str|}\"/>", "string")]
    [InlineData("<a><item size=\"1\"/><item |/></a>", "size")]
    public void ProposesWhatFits(string textWithCaret, string expectedLabel)
    {
        Assert.Contains(expectedLabel, Labels(textWithCaret));
    }

    [Theory]
    [InlineData("<a>text|</a>")]
    [InlineData("<!-- <xsl:|")]
    [InlineData("<a b=\"str|\"/>")]
    public void ProposesNothingInText(string textWithCaret)
    {
        Assert.Empty(Labels(textWithCaret));
    }

    [Fact]
    public void LeavesOutAttributesThatAreThere()
    {
        Assert.DoesNotContain("select", Labels("<xsl:sort select=\"a\" |/>"));
    }

    [Theory]
    [InlineData("<a><b>|</a>", "</b>")]
    [InlineData("<a><a>|</a>", "</a>")]
    [InlineData("<a>|</a>", null)]
    [InlineData("<a><b/>|</a>", null)]
    [InlineData("<a b=\"x>|\"></a>", null)]
    public void ClosesNewElements(string textWithCaret, string? expected)
    {
        int caret = textWithCaret.IndexOf('|');
        Assert.Equal(expected, XmlCompletion.MissingEndTag(textWithCaret.Remove(caret, 1), caret));
    }

    private static IEnumerable<string> Labels(string textWithCaret)
    {
        int caret = textWithCaret.IndexOf('|');
        return XmlCompletion
            .ProposalsAt(textWithCaret.Remove(caret, 1), caret, isStylesheet: true)
            .Proposals.Select(proposal => proposal.Label);
    }
}
