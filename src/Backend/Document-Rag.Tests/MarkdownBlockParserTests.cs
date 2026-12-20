using Document_Rag.Services.Ingestion.Chunking;
using Document_Rag.Services.Models.Ingestion;

namespace Document_Rag.Tests;

public sealed class MarkdownBlockParserTests
{
    [Fact]
    public void Parse_Heading_KeepsLevelAndLine()
    {
        var block = Assert.Single(MarkdownBlockParser.Parse("## Title"));

        Assert.Equal(MarkdownBlockKind.Heading, block.Kind);
        Assert.Equal(2, block.HeadingLevel);
        Assert.Equal(["## Title"], block.Lines);
    }

    [Fact]
    public void Parse_HashWithoutSpace_IsAParagraph()
    {
        var block = Assert.Single(MarkdownBlockParser.Parse("#hashtag"));

        Assert.Equal(MarkdownBlockKind.Paragraph, block.Kind);
    }

    [Fact]
    public void Parse_ConsecutiveLines_FormOneParagraph()
    {
        var block = Assert.Single(MarkdownBlockParser.Parse("first\nsecond"));

        Assert.Equal(MarkdownBlockKind.Paragraph, block.Kind);
        Assert.Equal("first\nsecond", block.Text);
    }

    [Fact]
    public void Parse_List_KeepsContinuationLinesWithTheirItem()
    {
        var block = Assert.Single(MarkdownBlockParser.Parse("- one\n  more\n- two"));

        Assert.Equal(MarkdownBlockKind.List, block.Kind);
        Assert.Equal(["- one\n  more", "- two"], block.Lines);
    }

    [Fact]
    public void Parse_Table_KeepsHeaderSeparatorAndRows()
    {
        var block = Assert.Single(MarkdownBlockParser.Parse("| a |\n|---|\n| 1 |"));

        Assert.Equal(MarkdownBlockKind.Table, block.Kind);
        Assert.Equal(3, block.Lines.Count);
    }

    [Theory]
    [InlineData("```cs\nx\n```", 3)]
    [InlineData("~~~\nx\n~~~", 3)]
    [InlineData("```\nx\ny", 3)] // unclosed fence runs to the end
    public void Parse_CodeFence_KeepsFencesAndBody(string markdown, int lineCount)
    {
        var block = Assert.Single(MarkdownBlockParser.Parse(markdown));

        Assert.Equal(MarkdownBlockKind.Code, block.Kind);
        Assert.Equal(lineCount, block.Lines.Count);
    }

    [Fact]
    public void Parse_BlankLinesAndThematicBreaks_AreDropped()
    {
        var blocks = MarkdownBlockParser.Parse("a\n\n---\n\nb");

        Assert.Equal(["a", "b"], blocks.Select(b => b.Text));
    }

    [Fact]
    public void Parse_LineEndings_AreEquivalent()
    {
        var lf = MarkdownBlockParser.Parse("# T\n\ntext\n- x");

        Assert.Equal(lf, MarkdownBlockParser.Parse("# T\r\n\r\ntext\r\n- x"), BlockComparer.Instance);
        Assert.Equal(lf, MarkdownBlockParser.Parse("# T\r\rtext\r- x"), BlockComparer.Instance);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n\t\n")]
    public void Parse_EmptyOrWhitespace_YieldsNoBlocks(string markdown) =>
        Assert.Empty(MarkdownBlockParser.Parse(markdown));

    private sealed class BlockComparer : IEqualityComparer<MarkdownBlock>
    {
        public static readonly BlockComparer Instance = new();

        public bool Equals(MarkdownBlock? x, MarkdownBlock? y) =>
            x!.Kind == y!.Kind && x.HeadingLevel == y.HeadingLevel && x.Lines.SequenceEqual(y.Lines);

        public int GetHashCode(MarkdownBlock obj) => obj.Text.GetHashCode();
    }
}
