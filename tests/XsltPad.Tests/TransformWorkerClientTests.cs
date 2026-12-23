using Xunit;
using XsltPad.Transformation;

namespace XsltPad.Tests;

public sealed class TransformWorkerClientTests : IDisposable
{
    private readonly TransformWorkerClient client = new();

    public void Dispose() => client.Dispose();

    [Fact]
    public async Task RunsXslt20Example()
    {
        TransformResult result = await TransformAsync(
            EmbeddedFile.ReadText("example.xsl"),
            EmbeddedFile.ReadText("example.xml")
        );

        Assert.Empty(result.Messages);
        Assert.Contains("<genre name=\"Science\" books=\"2\">", result.Output);
        Assert.Contains("<total>34.40</total>", result.Output);
    }

    [Fact]
    public async Task KeepsCharactersOutsideAscii()
    {
        TransformResult result = await TransformAsync(
            Stylesheet("<o><xsl:value-of select='.'/> ü</o>"),
            "<a>€ 😀 日本</a>"
        );

        Assert.Contains("<o>€ 😀 日本 ü</o>", result.Output);
    }

    [Fact]
    public async Task ReportsPlaceOfStylesheetError()
    {
        TransformResult result = await TransformAsync(Stylesheet("\n<xsl:value-of select='foo('/>"), "<a/>");

        Assert.Null(result.Output);
        TransformMessage message = Assert.Single(result.Messages);
        Assert.Equal(
            (MessageSeverity.Error, MessageSource.Stylesheet, 2),
            (message.Severity, message.Source, message.Line)
        );
        Assert.StartsWith("XPST0003", message.Text);
    }

    [Theory]
    [InlineData("<a>\n<b></a>", MessageSource.Input)]
    [InlineData("", MessageSource.Input)]
    public async Task ReportsMalformedInput(string input, MessageSource expectedSource)
    {
        TransformResult result = await TransformAsync(Stylesheet("<o/>"), input);

        Assert.Null(result.Output);
        Assert.Equal(expectedSource, Assert.Single(result.Messages).Source);
    }

    [Fact]
    public async Task ReportsMalformedStylesheet()
    {
        TransformResult result = await TransformAsync("<xsl:stylesheet", "<a/>");

        Assert.Null(result.Output);
        Assert.Equal(MessageSource.Stylesheet, Assert.Single(result.Messages).Source);
    }

    [Fact]
    public async Task ReportsRuntimeErrorOnce()
    {
        TransformResult result = await TransformAsync(
            Stylesheet("\n<xsl:value-of select='1 idiv count(//missing)'/>"),
            "<a/>"
        );

        Assert.Null(result.Output);
        TransformMessage message = Assert.Single(result.Messages);
        Assert.Equal((MessageSource.Stylesheet, 2), (message.Source, message.Line));
        Assert.StartsWith("FOAR0001", message.Text);
    }

    [Fact]
    public async Task ShowsXslMessage()
    {
        TransformResult result = await TransformAsync(
            Stylesheet("<xsl:message>hello</xsl:message><o/>"),
            "<a/>"
        );

        Assert.NotNull(result.Output);
        TransformMessage message = Assert.Single(result.Messages);
        Assert.Equal((MessageSeverity.Information, "hello"), (message.Severity, message.Text));
    }

    [Fact]
    public async Task FindsFilesNextToSavedStylesheet()
    {
        string folder = Directory.CreateTempSubdirectory("XsltPad tests ").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "included.xsl"), Stylesheet("<included/>"), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "other file.xml"), "<x>other</x>", TestContext.Current.CancellationToken);
            TransformResult result = await client.TransformAsync(
                new TransformRequest(
                    """
                    <xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
                      <xsl:include href="included.xsl"/>
                      <xsl:template match="/a"><o><xsl:value-of select="doc('other%20file.xml'), unparsed-text('other%20file.xml')"/></o></xsl:template>
                      <xsl:template match="/" priority="2"><xsl:apply-templates/></xsl:template>
                    </xsl:stylesheet>
                    """,
                    Path.Combine(folder, "main.xsl"),
                    "<a/>",
                    null
                ),
                TestContext.Current.CancellationToken
            );

            Assert.Empty(result.Messages);
            Assert.Contains("<o>other &lt;x&gt;other&lt;/x&gt;</o>", result.Output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task SurvivesEndlessRecursion()
    {
        TransformResult crashed = await TransformAsync(
            """
            <xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/" name="again"><o><xsl:call-template name="again"/></o></xsl:template>
            </xsl:stylesheet>
            """,
            "<a/>"
        );
        Assert.Null(crashed.Output);
        Assert.Contains("crashed", Assert.Single(crashed.Messages).Text);

        TransformResult next = await TransformAsync(Stylesheet("<o/>"), "<a/>");
        Assert.NotNull(next.Output);
    }

    [Fact]
    public async Task CanBeStopped()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        string endless = Stylesheet("<xsl:value-of select='count(for $x in 1 to 2000000000, $y in 1 to 2000000000 return (if ($x * $y = -1) then 1 else ()))'/>");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.TransformAsync(new TransformRequest(endless, null, "<a/>", null), cancellation.Token)
        );

        TransformResult next = await TransformAsync(Stylesheet("<o/>"), "<a/>");
        Assert.NotNull(next.Output);
    }

    [Fact]
    public async Task PassesParametersWithTheirDeclaredType()
    {
        string stylesheet = """
            <xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:p="urn:p" exclude-result-prefixes="xs p">
              <xsl:param name="size" as="xs:integer" select="1"/>
              <xsl:param name="p:name" required="yes"/>
              <xsl:template match="/"><o><xsl:value-of select="$size + 1, $p:name"/></o></xsl:template>
            </xsl:stylesheet>
            """;
        IReadOnlyList<StylesheetParameter> parameters = StylesheetInspector.FindParameters(stylesheet)!;
        Assert.Equal(["size", "{urn:p}name"], parameters.Select(parameter => parameter.Name));

        TransformResult result = await client.TransformAsync(
            new TransformRequest(
                stylesheet,
                null,
                "<a/>",
                null,
                new Dictionary<string, string> { ["size"] = "41", ["{urn:p}name"] = "x" }
            ),
            TestContext.Current.CancellationToken
        );

        Assert.Empty(result.Messages);
        Assert.Contains("<o>42 x</o>", result.Output);
    }

    [Theory]
    [InlineData("//p:b", new[] { "<p:b xmlns:p=\"urn:p\">1</p:b>" }, false)]
    [InlineData("count(//p:b), 'x'", new[] { "1", "x" }, false)]
    [InlineData("//p:b[", new string[0], true)]
    public async Task EvaluatesXPath(string expression, string[] expectedItems, bool isError)
    {
        string input = "<a xmlns:p='urn:p'><p:b>1</p:b></a>";
        XPathResult result = await client.EvaluateAsync(
            new XPathRequest(expression, input, null, StylesheetInspector.FindNamespaces(input), ""),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(expectedItems, result.Items);
        Assert.Equal(isError, result.Error is not null);
    }

    private static string Stylesheet(string templateContent) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>"
        + $"<xsl:template match='/'>{templateContent}</xsl:template></xsl:stylesheet>";

    private Task<TransformResult> TransformAsync(string stylesheet, string input) =>
        client.TransformAsync(
            new TransformRequest(stylesheet, null, input, null),
            TestContext.Current.CancellationToken
        );
}
