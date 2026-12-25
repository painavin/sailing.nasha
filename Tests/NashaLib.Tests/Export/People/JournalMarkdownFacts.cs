/*
 * Module Name
 *
 *      JournalMarkdownFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *
 * Abstract
 *
 *      Facts about the TipTap to Markdown converter, above all that an
 *      unknown block is named in the text and never dropped.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class JournalMarkdownFacts
{
    private static string Doc(string content) =>
        $$"""{"type":"doc","content":[{{content}}]}""";

    [Fact]
    public void HeadingsParagraphsAndMarksAreConverted()
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                """
                {"type":"heading","attrs":{"level":3},"content":[{"type":"text","text":"Day 2"}]},
                {"type":"paragraph","content":[
                  {"type":"text","text":"Sailed "},
                  {"type":"text","text":"well","marks":[{"type":"bold"}]},
                  {"type":"text","text":" and "},
                  {"type":"text","text":"fast","marks":[{"type":"italic"}]},
                  {"type":"text","text":" to "},
                  {"type":"text","text":"port","marks":[{"type":"link","attrs":{"href":"https://example.org"}}]}]}
                """
            )
        );

        Assert.Equal(
            "### Day 2\n\nSailed **well** and *fast* to [port](https://example.org)\n",
            markdown
        );
    }

    [Fact]
    public void ListsQuotesRulesAndCodeAreConverted()
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                """
                {"type":"bulletList","content":[
                  {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Rope"}]}]},
                  {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Fuel"}]}]}]},
                {"type":"orderedList","content":[
                  {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Up"}]}]}]},
                {"type":"blockquote","content":[{"type":"paragraph","content":[{"type":"text","text":"Fair winds"}]}]},
                {"type":"horizontalRule"},
                {"type":"codeBlock","content":[{"type":"text","text":"N 26"}]}
                """
            )
        );

        Assert.Equal(
            "- Rope\n- Fuel\n\n1. Up\n\n> Fair winds\n\n---\n\n```\nN 26\n```\n",
            markdown
        );
    }

    [Fact]
    public void APhotoKeepsItsMediaIdAndAVideoItsAddress()
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                """
                {"type":"image","attrs":{"mediaId":"m1","alt":"Sunset"}},
                {"type":"youtube","attrs":{"src":"https://youtu.be/x"}}
                """
            )
        );

        Assert.Equal("![Sunset](media:m1)\n\n<https://youtu.be/x>\n", markdown);
    }

    [Theory]
    [InlineData("callout")]
    [InlineData("cards")]
    [InlineData("pageBreak")]
    public void ABlockTheConverterDoesNotKnowIsNamedNeverDropped(string type)
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                $$"""
                {"type":"paragraph","content":[{"type":"text","text":"Before"}]},
                {"type":"{{type}}","content":[]},
                {"type":"paragraph","content":[{"type":"text","text":"After"}]}
                """
            )
        );

        Assert.Equal($"Before\n\n[unsupported: {type}]\n\nAfter\n", markdown);
    }

    [Fact]
    public void AnUnknownMarkIsNamedAfterItsText()
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                """
                {"type":"paragraph","content":[
                  {"type":"text","text":"x","marks":[{"type":"label"}]}]}
                """
            )
        );

        Assert.Equal("x[unsupported: label mark]\n", markdown);
    }

    [Fact]
    public void MarkdownCharactersInPlainTextAreEscaped()
    {
        string markdown = JournalMarkdown.Convert(
            Doc(
                """{"type":"paragraph","content":[{"type":"text","text":"a*b_c"}]}"""
            )
        );

        Assert.Equal("a\\*b\\_c\n", markdown);
    }

    [Fact]
    public void AnEmptyBodyIsEmptyAndABodyThatIsNotADocumentIsNamed()
    {
        Assert.Equal(string.Empty, JournalMarkdown.Convert(""));
        Assert.Equal("[unsupported: body]\n", JournalMarkdown.Convert("[1]"));
    }
}
