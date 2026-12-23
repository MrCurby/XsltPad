using Xunit;
using XsltPad.Transformation;

namespace XsltPad.Tests;

public sealed class StylesheetInspectorTests
{
    [Theory]
    [InlineData("""<xsl:output indent="yes"/>""", "xml")]
    [InlineData("""<xsl:output method="html"/>""", "html")]
    [InlineData("""<xsl:output method="text"/><xsl:output encoding="UTF-8"/>""", "txt")]
    [InlineData("<not closed", "xml")]
    public void ProposesTheExtensionOfTheOutput(string content, string extension) =>
        Assert.Equal(
            extension,
            StylesheetInspector.FindOutputExtension(
                $"""<xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">{content}</xsl:stylesheet>"""
            )
        );
}
