using Xunit;
using XsltPad.Editing;

namespace XsltPad.Tests;

/// <summary>The caret is written as |.</summary>
public sealed class SmartIndentationTests
{
    [Theory]
    // More than the right indentation: back to it.
    [InlineData("<a>\n        |<b/>\n</a>", "<a>\n  |<b/>\n</a>")]
    [InlineData("<a>\n  <b/>\n      |\n</a>", "<a>\n  <b/>\n  |\n</a>")]
    // Already there: up to the line before.
    [InlineData("<a>\n  <b/>\n  |\n</a>", "<a>\n  <b/>|\n</a>")]
    [InlineData("<a>\n  |<b/>\n</a>", "<a>|<b/>\n</a>")]
    [InlineData("<a>\n|\n</a>", "<a>|\n</a>")]
    [InlineData("<a>\r\n  <b/>  \r\n  |\r\n</a>", "<a>\r\n  <b/>|\r\n</a>")]
    // The line before is empty: the text moves up and stays indented.
    [InlineData("<a>\n\n  |<b/>\n</a>", "<a>\n  |<b/>\n</a>")]
    [InlineData("<a>\r\n    \r\n  |<b/>\r\n</a>", "<a>\r\n  |<b/>\r\n</a>")]
    [InlineData("<a>\n  <b/>\n\n|</a>", "<a>\n  <b/>\n|</a>")]
    // Words and attributes do not grow together.
    [InlineData("<a>one\n  |two</a>", "<a>one |two</a>")]
    [InlineData("<a x='1'\n    |y='2'/>", "<a x='1' |y='2'/>")]
    // Files with another style keep it.
    [InlineData("<a>\n\t<b/>\n\t\t\t|<c/>\n</a>", "<a>\n\t<b/>\n\t|<c/>\n</a>")]
    [InlineData("<a>\n    <b/>\n      |<c/>\n</a>", "<a>\n    <b/>\n    |<c/>\n</a>")]
    // Everywhere else the key does what it always does.
    [InlineData("<a>\n  <b|/>\n</a>", null)]
    [InlineData("  |<a/>", null)]
    public void Backspace(string before, string? expected) => Check(SmartIndentation.Backspace, before, expected);

    [Theory]
    [InlineData("<a>|\n  <b/>\n</a>", "<a>|<b/>\n</a>")]
    [InlineData("<a>\n  |\n  <b/>\n</a>", "<a>\n  |<b/>\n</a>")]
    [InlineData("<a>one|\r\n  two</a>", "<a>one| two</a>")]
    [InlineData("<a>|<b/>\n</a>", null)]
    [InlineData("<a/>|", null)]
    public void Delete(string before, string? expected) => Check(SmartIndentation.Delete, before, expected);

    [Theory]
    [InlineData("<a>\n  <b>|</b>\n</a>", "<a>\n  <b>\n    |\n  </b>\n</a>")]
    [InlineData("<a>|text</a>", null)]
    [InlineData("<a/>|", null)]
    public void Enter(string before, string? expected) => Check(SmartIndentation.Enter, before, expected);

    [Theory]
    [InlineData("<a>\n  <b>\n|\n  </b>\n</a>", "<a>\n  <b>\n    |\n  </b>\n</a>")]
    [InlineData("<a>\n  |<b/>\n</a>", null)]
    public void Tab(string before, string? expected) => Check(SmartIndentation.Tab, before, expected);

    [Theory]
    [InlineData("<a>\n<|\n</a>", "<a>\n  <|\n</a>")]
    [InlineData("<a>\n  <b>\n    </|\n</a>", "<a>\n  <b>\n  </|\n</a>")]
    [InlineData("<a>\n  <b/><|\n</a>", null)]
    public void TagBegun(string before, string? expected) => Check(SmartIndentation.TagBegun, before, expected);

    [Theory]
    [InlineData("<a>\n  <b>\n|", "    ")]
    [InlineData("<a>\n  <b>\n    <c>text</c>\n  </b>\n|", "  ")]
    [InlineData("<a>\n  <b/>\n|</a>", "")]
    [InlineData("<a>\n  <b x='1'\n|", "      ")]
    [InlineData("<a>\n  <b x='1'\n     y='2'\n|", "     ")]
    [InlineData("<!-- one\n     two\n|", "     ")]
    [InlineData("<?xml version='1.0'?>\n|", "")]
    public void IndentationOfANewLine(string textBefore, string expected)
    {
        int lineStart = textBefore.IndexOf('|');

        Assert.Equal(expected, SmartIndentation.IndentationAt(textBefore.Remove(lineStart, 1), lineStart));
    }

    private static void Check(Func<string, int, TextEdit?> key, string before, string? expected)
    {
        int caret = before.IndexOf('|');
        string text = before.Remove(caret, 1);

        TextEdit? edit = key(text, caret);

        string? after = edit is { } change
            ? text.Remove(change.Start, change.Length)
                .Insert(change.Start, change.Replacement)
                .Insert(change.Caret, "|")
            : null;
        Assert.Equal(expected, after);
    }
}
