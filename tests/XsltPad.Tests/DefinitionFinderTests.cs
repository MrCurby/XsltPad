using Xunit;
using XsltPad.Editing;

namespace XsltPad.Tests;

/// <summary>In the examples, | stands before the character with the cursor and § before the definition.</summary>
public sealed class DefinitionFinderTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "stylesheets");
    private static readonly string MainPath = Path.Combine(Folder, "main.xsl");
    private static readonly string LibraryPath = Path.Combine(Folder, "library.xsl");

    [Theory]
    // Global, also when it is defined later.
    [InlineData("""<xsl:template match="/"><a b="{$to|tal}"/></xsl:template><xsl:variable name="§total"/>""")]
    [InlineData("""<xsl:param name="§total"/><xsl:template match="/"><xsl:if test="1 = |$total"/></xsl:template>""")]
    // The nearest one before the use, and none from another scope.
    [InlineData(
        """<xsl:variable name="x"/><xsl:template match="/"><xsl:variable name="x"/><xsl:variable name="§x"/><p><xsl:value-of select="$|x"/></p><xsl:variable name="x"/></xsl:template>"""
    )]
    [InlineData(
        """<xsl:template match="a"><xsl:variable name="x"/></xsl:template><xsl:template match="b"><p><xsl:variable name="x"/></p><xsl:value-of select="$x|"/></xsl:template><xsl:variable name="§x"/>"""
    )]
    // The variable does not exist yet in its own definition.
    [InlineData(
        """<xsl:function name="f:a"><xsl:param name="§x"/><xsl:variable name="x" select="$|x + 1"/></xsl:function>"""
    )]
    [InlineData(
        """<xsl:function name="f:a"><xsl:param name="§x"/><xsl:variable name="x"><xsl:value-of select="$|x"/></xsl:variable></xsl:function>"""
    )]
    [InlineData("""<xsl:variable name="x"/><xsl:variable name="y" select="for $§x in 1 to 3 return $|x"/>""")]
    // Functions by name and number of parameters.
    [InlineData(
        """<xsl:function name="f:a"/><xsl:function name="§f:a"><xsl:param name="x"/><xsl:param name="y"/></xsl:function><xsl:variable name="v" select="f:|a('1,2', max((3, 4)))"/>"""
    )]
    [InlineData("""<xsl:function name="§f:a"/><xsl:variable name="v" select="1 + |f:a ( )"/>""")]
    [InlineData("""<xsl:function xmlns:g="functions" name="§g:a"/><xsl:variable name="v" select="f:a|()"/>""")]
    [InlineData("""<xsl:template name="§row"/><xsl:template match="/"><xsl:call-template name="r|ow"/></xsl:template>""")]
    [InlineData(
        """<xsl:template name="cell"><xsl:param name="x"/></xsl:template><xsl:template name="row"><xsl:param name="§x"/></xsl:template><xsl:template match="/"><xsl:call-template name="row"><xsl:with-param name="|x"/></xsl:call-template></xsl:template>"""
    )]
    [InlineData("""<xsl:key name="§books" match="b" use="@id"/><xsl:variable name="v" select="key('bo|oks', 'x')"/>""")]
    [InlineData(
        """<xsl:attribute-set name="a"/><xsl:attribute-set name="§b"/><xsl:template match="/"><p xsl:use-attribute-sets="a |b"/></xsl:template>"""
    )]
    public void FindsTheDefinition(string content)
    {
        string marked = Stylesheet(content);
        string text = marked.Replace("|", "").Replace("§", "");
        int offset = marked.Replace("§", "").IndexOf('|');

        Reference? reference = DefinitionFinder.ReferenceAt(text, offset);

        Assert.NotNull(reference);
        Assert.Equal(
            new Definition(null, marked.Replace("|", "").IndexOf('§')),
            new DefinitionFinder(_ => null, []).Find(text, null, reference)
        );
    }

    [Theory]
    [InlineData("""<xsl:variable name="to|tal"/>""")]
    [InlineData("""<xsl:variable name="v" select="'$to|tal'"/>""")]
    [InlineData("""<xsl:variable name="v" select="con|cat('a', 'b')"/>""")]
    [InlineData("""<xsl:variable name="v" select="for $n|ame in 1 to 3 return 1"/>""")]
    [InlineData("""<p title="$to|tal"/>""")]
    [InlineData("""<p>$to|tal</p>""")]
    [InlineData("""<xsl:variable name="v" select="ancestor::te|xt()"/>""")]
    [InlineData("""<xsl:variable name="v" select="| "/>""")]
    public void IgnoresWhatIsNoReference(string content)
    {
        string marked = Stylesheet(content);
        Assert.Null(DefinitionFinder.ReferenceAt(marked.Replace("|", ""), marked.IndexOf('|')));
    }

    [Fact]
    public void FollowsIncludedFiles()
    {
        string main = Stylesheet(
            """<xsl:include href="library.xsl"/><xsl:variable name="here"/><xsl:variable name="v" select="$shared + f:missing()"/>"""
        );
        // Includes the main file again, which must not go round in circles.
        string library = Stylesheet(
            """<xsl:import href="main.xsl"/><xsl:variable name="shared"/><xsl:variable name="w" select="$here"/>"""
        );
        var files = new Dictionary<string, string> { [MainPath] = main, [LibraryPath] = library };
        var finder = new DefinitionFinder(files.GetValueOrDefault, []);

        Assert.Equal(
            new Definition(LibraryPath, library.IndexOf("shared", StringComparison.Ordinal)),
            finder.Find(main, MainPath, ReferenceTo(main, "shared +"))
        );
        Assert.Equal(new Definition(LibraryPath, 0), finder.Find(main, MainPath, ReferenceTo(main, "library.xsl")));
        Assert.Null(finder.Find(main, MainPath, ReferenceTo(main, "f:missing")));
    }

    [Fact]
    public void FindsWhatAnIncludingStylesheetDefines()
    {
        string main = Stylesheet("""<xsl:include href="library.xsl"/><xsl:variable name="here"/>""");
        string library = Stylesheet("""<xsl:variable name="w" select="$here"/>""");
        string unrelated = Stylesheet("""<xsl:variable name="here"/>""");
        string unrelatedPath = Path.Combine(Folder, "unrelated.xsl");
        var files = new Dictionary<string, string>
        {
            [MainPath] = main,
            [LibraryPath] = library,
            [unrelatedPath] = unrelated,
        };

        Assert.Equal(
            new Definition(MainPath, main.IndexOf("here", StringComparison.Ordinal)),
            new DefinitionFinder(files.GetValueOrDefault, [unrelatedPath, LibraryPath, MainPath]).Find(
                library,
                LibraryPath,
                ReferenceTo(library, "here")
            )
        );
    }

    private static Reference ReferenceTo(string text, string use) =>
        DefinitionFinder.ReferenceAt(text, text.LastIndexOf(use, StringComparison.Ordinal) + 1)!;

    private static string Stylesheet(string content) =>
        $"""<xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:f="functions">{content}</xsl:stylesheet>""";
}
