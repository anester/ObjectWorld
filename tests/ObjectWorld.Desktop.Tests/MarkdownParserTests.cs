using ObjectWorld.Desktop.Views.Markdown;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §4: one test per construct of the Markdown subset, plus the "never throws" rule.</summary>
public sealed class MarkdownParserTests
{
    private static T Single<T>(string markdown) where T : MdBlock => Assert.IsType<T>(Assert.Single(MarkdownParser.Parse(markdown)));

    [Fact]
    public void Headings_OneToFour_DeeperClampTo4()
    {
        var blocks = MarkdownParser.Parse("# One\n## Two ##\n### Three\n#### Four\n###### Six");
        Assert.Equal([1, 2, 3, 4, 4], blocks.Cast<MdHeading>().Select(h => h.Level));
        Assert.Equal("Two", MarkdownParser.PlainText(((MdHeading)blocks[1]).Inlines));
    }

    [Fact]
    public void Paragraphs_JoinLines_SplitOnBlank()
    {
        var blocks = MarkdownParser.Parse("first line\nsecond line\n\nnext");
        Assert.Equal(2, blocks.Count);
        Assert.Equal("first line second line", MarkdownParser.PlainText(((MdParagraph)blocks[0]).Inlines));
    }

    [Fact]
    public void HardBreak_TwoSpacesOrBackslash()
    {
        var p = Single<MdParagraph>("a  \nb\\\nc");
        Assert.Equal(2, p.Inlines.OfType<MdLineBreak>().Count());
        Assert.Equal("a\nb\nc", MarkdownParser.PlainText(p.Inlines));
    }

    [Fact]
    public void Emphasis_BoldItalicAndBoth()
    {
        var p = Single<MdParagraph>("**bold** *it* _also_ ***both*** snake_case_name");
        Assert.Equal("bold", MarkdownParser.PlainText(Assert.IsType<MdBold>(p.Inlines[0]).Inlines));
        Assert.Contains(p.Inlines, i => i is MdItalic { Inlines: [MdText { Text: "it" }] });
        Assert.Contains(p.Inlines, i => i is MdItalic { Inlines: [MdText { Text: "also" }] });
        Assert.Contains(p.Inlines, i => i is MdBold { Inlines: [MdItalic] });
        Assert.EndsWith(" snake_case_name", Assert.IsType<MdText>(p.Inlines[^1]).Text);
    }

    [Fact]
    public void UnclosedEmphasis_StaysText()
    {
        var p = Single<MdParagraph>("2 * 3 and **open");
        Assert.Equal("2 * 3 and **open", Assert.IsType<MdText>(Assert.Single(p.Inlines)).Text);
    }

    [Fact]
    public void InlineCode_IsLiteral()
    {
        var p = Single<MdParagraph>("use `a*b*c` or `` x`y ``");
        var codes = p.Inlines.OfType<MdCode>().Select(c => c.Code).ToList();
        Assert.Equal(["a*b*c", "x`y"], codes);
    }

    [Fact]
    public void Escapes_ProduceLiterals()
    {
        var p = Single<MdParagraph>(@"\*not italic\* and \[x\]");
        Assert.Equal("*not italic* and [x]", MarkdownParser.PlainText(p.Inlines));
    }

    [Fact]
    public void FencedCode_KeepsInfoAndText()
    {
        var code = Single<MdCodeBlock>("```csharp workspace\nvar x = 1;\n\n  // **not bold**\n```");
        Assert.Equal("csharp workspace", code.Info);
        Assert.Equal("var x = 1;\n\n  // **not bold**", code.Code);
    }

    [Fact]
    public void FencedCode_Unclosed_RunsToEnd()
    {
        var code = Single<MdCodeBlock>("~~~\na\nb");
        Assert.Equal("", code.Info);
        Assert.Equal("a\nb", code.Code);
    }

    [Fact]
    public void Lists_BulletAndNumbered_Nested()
    {
        var list = Single<MdList>("- one\n- two\n  1. a\n  2. b\n- three");
        Assert.False(list.Ordered);
        Assert.Equal(3, list.Items.Count);
        var nested = Assert.IsType<MdList>(list.Items[1][1]);
        Assert.True(nested.Ordered);
        Assert.Equal(2, nested.Items.Count);
    }

    [Fact]
    public void NumberedList_KeepsStart_AndLazyContinuation()
    {
        var list = Single<MdList>("3. three\ncontinued\n4. four");
        Assert.Equal(3, list.Start);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal("three continued", MarkdownParser.PlainText(((MdParagraph)list.Items[0][0]).Inlines));
    }

    [Fact]
    public void Table_HeaderAlignmentsAndRows()
    {
        var table = Single<MdTable>("| Name | Type | Size |\n|:-----|:----:|-----:|\n| `a\\|b` | text |\n| x | y | z |");
        Assert.Equal(3, table.Header.Count);
        Assert.Equal([MdAlign.Left, MdAlign.Center, MdAlign.Right], table.Alignments);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("a|b", Assert.IsType<MdCode>(Assert.Single(table.Rows[0][0])).Code);
        Assert.Empty(table.Rows[0][2]); // a short row is padded
    }

    [Fact]
    public void Quote_HoldsBlocks()
    {
        var quote = Single<MdQuote>("> # Title\n> text\n> more");
        Assert.IsType<MdHeading>(quote.Blocks[0]);
        Assert.Equal("text more", MarkdownParser.PlainText(((MdParagraph)quote.Blocks[1]).Inlines));
    }

    [Fact]
    public void Rules()
    {
        Assert.All(MarkdownParser.Parse("---\n\n* * *\n\n___"), b => Assert.IsType<MdRule>(b));
    }

    [Fact]
    public void Links_HelpWebAndOther()
    {
        var p = Single<MdParagraph>("[topic](help:shell/ribbon) [web](https://example.com \"t\") [file](C:/x) <https://a.b/c>");
        var links = p.Inlines.OfType<MdLink>().ToList();
        Assert.Equal(["help:shell/ribbon", "https://example.com", "C:/x", "https://a.b/c"], links.Select(l => l.Target));
        Assert.True(Views.Markdown.MarkdownView.IsLink(links[0].Target));
        Assert.True(Views.Markdown.MarkdownView.IsLink(links[1].Target));
        Assert.False(Views.Markdown.MarkdownView.IsLink(links[2].Target));
        Assert.False(Views.Markdown.MarkdownView.IsLink("help:"));
    }

    [Fact]
    public void Images()
    {
        var p = Single<MdParagraph>("![The ribbon](help-image:ribbon.png)");
        var image = Assert.IsType<MdImage>(Assert.Single(p.Inlines));
        Assert.Equal("help-image:ribbon.png", image.Target);
        Assert.Equal("The ribbon", image.Alt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[unclosed link(")]
    [InlineData("| a |\n|---|\n|")]
    [InlineData("```")]
    [InlineData("- \n-\n1.")]
    [InlineData("> \n>")]
    [InlineData("`` ` ``` **_*")]
    [InlineData("<html><b>raw</b></html>")]
    public void OddInput_NeverThrows(string? markdown)
    {
        _ = MarkdownParser.Parse(markdown);
    }

    [Fact]
    public void UnsupportedSyntax_IsText()
    {
        var p = Single<MdParagraph>("<b>raw</b> ~~strike~~");
        Assert.Equal("<b>raw</b> ~~strike~~", MarkdownParser.PlainText(p.Inlines));
    }
}
