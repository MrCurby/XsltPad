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

    [Theory]
    [InlineData("<xsl:i|", "xsl:if", "xsl:if test=\"|\"></xsl:if>")]
    [InlineData("<|", "xsl:choose", "xsl:choose>|</xsl:choose>")]
    [InlineData("<xsl:|", "xsl:next-match", "xsl:next-match/>|")]
    [InlineData("<xsl:| test=\"a\">", "xsl:if", "xsl:if|")]
    public void InsertsWholeElement(string textWithCaret, string label, string expectedWithCaret)
    {
        int caret = textWithCaret.IndexOf('|');
        CompletionProposal proposal = XmlCompletion
            .ProposalsAt(textWithCaret.Remove(caret, 1), caret, isStylesheet: true)
            .Proposals.Single(proposal => proposal.Label == label);
        Assert.Equal(expectedWithCaret, proposal.Insertion.Insert(proposal.Insertion.Length - proposal.CaretFromEnd, "|"));
    }

    [Theory]
    [InlineData("<a b=\"x|\" c=\"\"/>", "<a b=\"x\" c=\"|\"/>")]
    [InlineData("<a b=\"x|\"></a>", "<a b=\"x\">|</a>")]
    [InlineData("<a b=\"x|y\"/>", null)]
    [InlineData("<a>|\"</a>", null)]
    public void TabGoesToNextField(string textWithCaret, string? expectedWithCaret)
    {
        int caret = textWithCaret.IndexOf('|');
        string text = textWithCaret.Remove(caret, 1);
        int? nextField = XmlCompletion.NextFieldAfter(text, caret);
        Assert.Equal(expectedWithCaret, nextField is null ? null : text.Insert(nextField.Value, "|"));
    }

    [Theory]
    [InlineData("<xsl:value-of select=\"pr|\"/>", "price")]
    [InlineData("<xsl:value-of select=\"@|\"/>", "genre")]
    public void ProposesNamesOfInput(string textWithCaret, string expectedLabel)
    {
        int caret = textWithCaret.IndexOf('|');
        CompletionProposals proposals = XmlCompletion.ProposalsAt(
            textWithCaret.Remove(caret, 1),
            caret,
            isStylesheet: true,
            "<book genre=\"x\"><price/></book>"
        );
        Assert.Contains(expectedLabel, proposals.Proposals.Select(proposal => proposal.Label));
    }

    private static IEnumerable<string> Labels(string textWithCaret)
    {
        int caret = textWithCaret.IndexOf('|');
        return XmlCompletion
            .ProposalsAt(textWithCaret.Remove(caret, 1), caret, isStylesheet: true)
            .Proposals.Select(proposal => proposal.Label);
    }
}
