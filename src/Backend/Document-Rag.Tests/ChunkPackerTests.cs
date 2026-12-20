using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Ingestion.Chunking;
using Document_Rag.Services.Models.Ingestion;
using Document_Rag.Services.Options;

namespace Document_Rag.Tests;

public sealed class ChunkPackerTests
{
    private static MarkdownBlock Para(string text) => new(MarkdownBlockKind.Paragraph, [text]);
    private static MarkdownBlock Heading(int level, string title) =>
        new(MarkdownBlockKind.Heading, [$"{new string('#', level)} {title}"], level);

    [Fact]
    public void Pack_NoBlocks_YieldsNoChunks() =>
        Assert.Empty(ChunkPacker.Pack([], 0, 100));

    [Fact]
    public void Pack_ContentWithinMax_IsOneChunkWithoutHeadingPath()
    {
        var chunk = Assert.Single(ChunkPacker.Pack([Heading(1, "A"), Para("hello")], 0, 100));

        Assert.Null(chunk.HeadingPath);
        Assert.Equal("# A\n\nhello", chunk.Text);
    }

    [Fact]
    public void Pack_Headings_BuildNestedPathsAndResetOnHigherLevel()
    {
        var body = new string('x', 30);
        var chunks = ChunkPacker.Pack(
            [Heading(1, "A"), Para(body), Heading(2, "B"), Para(body), Heading(1, "C"), Para(body)], 0, 40);

        Assert.Equal(["A", "A > B", "C"], chunks.Select(c => c.HeadingPath));
    }

    [Fact]
    public void Pack_TextBeforeFirstHeading_HasNoPath()
    {
        var chunks = ChunkPacker.Pack([Para(new string('x', 30)), Heading(1, "A"), Para(new string('y', 30))], 0, 40);

        Assert.Equal([null, "A"], chunks.Select(c => c.HeadingPath));
    }

    [Fact]
    public void Pack_LongText_KeepsEveryChunkWithinMaxAndLosesNothing()
    {
        var text = string.Join(" ", Enumerable.Range(1, 50).Select(n => $"Sentence number {n:D2} is here."));

        var chunks = ChunkPacker.Pack([Para(text)], 0, 100);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 100));
        for (var n = 1; n <= 50; n++)
            Assert.Contains(chunks, c => c.Text.Contains($"number {n:D2} "));
    }

    [Fact]
    public void Pack_ShortPreviousUnit_IsCarriedIntoTheNextChunk()
    {
        string a = new('a', 60), b = new('b', 20), c = new('c', 60);

        var chunks = ChunkPacker.Pack([Para(a), Para(b), Para(c)], 0, 100);

        Assert.Equal([$"{a}\n\n{b}", $"{b}\n\n{c}"], chunks.Select(x => x.Text));
    }

    [Fact]
    public void Pack_LongPreviousUnit_IsNotCarriedOver()
    {
        string a = new('a', 60), b = new('b', 30), c = new('c', 60);

        var chunks = ChunkPacker.Pack([Para(a), Para(b), Para(c)], 0, 100);

        Assert.Equal([$"{a}\n\n{b}", c], chunks.Select(x => x.Text));
    }

    [Fact]
    public void Pack_UndersizedChunks_MergeAcrossSectionsKeepingOnlyTheSharedPath()
    {
        var chunks = ChunkPacker.Pack(
            [Heading(1, "A"), Para(new string('x', 10)), Heading(1, "B"), Para(new string('y', 10)),
             Heading(1, "C"), Para(new string('z', 70))], 50, 100);

        Assert.Equal(2, chunks.Count);
        Assert.Null(chunks[0].HeadingPath);
        Assert.Contains("# A", chunks[0].Text);
        Assert.Contains("# B", chunks[0].Text);
        Assert.Equal("C", chunks[1].HeadingPath);
    }

    [Fact]
    public void Pack_UndersizedLastChunk_MergesIntoThePreviousOne()
    {
        var chunks = ChunkPacker.Pack(
            [Heading(1, "A"), Para(new string('x', 55)), Heading(1, "B"), Para(new string('y', 55)),
             Heading(1, "C"), Para(new string('z', 5))], 50, 100);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("A", chunks[0].HeadingPath);
        Assert.Null(chunks[1].HeadingPath);
        Assert.EndsWith("# C\n\nzzzzz", chunks[1].Text);
    }

    [Fact]
    public void Pack_UndersizedChunk_StaysSeparateWhenMergeWouldExceedMax()
    {
        var chunks = ChunkPacker.Pack(
            [Heading(1, "A"), Para(new string('x', 85)), Heading(1, "B"), Para(new string('y', 10)),
             Heading(1, "C"), Para(new string('z', 85))], 50, 100);

        Assert.Equal(["A", "B", "C"], chunks.Select(c => c.HeadingPath));
    }

    [Fact]
    public void Pack_OversizedParagraph_SplitsOnSentenceBoundaries()
    {
        var chunks = ChunkPacker.Pack([Para("One two three. Four five six. Seven eight nine.")], 0, 30);

        Assert.Equal(["One two three. Four five six.", "Seven eight nine."], chunks.Select(c => c.Text));
    }

    [Fact]
    public void Pack_OversizedList_SplitsPerItem()
    {
        var items = new[] { "- " + new string('a', 18), "- " + new string('b', 18), "- " + new string('c', 18) };

        var chunks = ChunkPacker.Pack([new MarkdownBlock(MarkdownBlockKind.List, items)], 0, 45);

        Assert.Equal([$"{items[0]}\n{items[1]}", items[2]], chunks.Select(c => c.Text));
    }

    [Fact]
    public void Pack_OversizedTable_RepeatsHeaderAndSeparatorInEveryChunk()
    {
        var lines = new[] { "| h |", "|---|" }.Concat(Enumerable.Range(0, 10).Select(n => $"| row{n:D2} |")).ToList();

        var chunks = ChunkPacker.Pack([new MarkdownBlock(MarkdownBlockKind.Table, lines)], 0, 40);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.StartsWith("| h |\n|---|\n", c.Text);
            Assert.True(c.Text.Length <= 40);
        });
        for (var n = 0; n < 10; n++)
            Assert.Contains(chunks, c => c.Text.Contains($"| row{n:D2} |"));
    }

    [Fact]
    public void Pack_OversizedCode_ReclosesFencesOnEveryChunk()
    {
        var lines = new[] { "```cs" }.Concat(Enumerable.Range(1, 8).Select(n => $"line-{n:D2}")).Append("```").ToList();

        var chunks = ChunkPacker.Pack([new MarkdownBlock(MarkdownBlockKind.Code, lines)], 0, 40);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.StartsWith("```cs\n", c.Text);
            Assert.EndsWith("\n```", c.Text);
            Assert.True(c.Text.Length <= 40);
        });
    }

    [Fact]
    public void Pack_TokenLongerThanMax_IsHardCutWithoutLoss()
    {
        var chunks = ChunkPacker.Pack([Para(new string('x', 250))], 0, 100);

        Assert.All(chunks, c => Assert.True(c.Text.Length <= 100));
        Assert.Equal(250, chunks.Sum(c => c.Text.Length));
    }

    [Fact]
    public async Task ChunkAsync_UsesTheConfiguredSizes()
    {
        var service = new ChunkingService(
            Options.Create(new RagOptions { MinChunkChars = 0, MaxChunkChars = 40 }),
            NullLogger<ChunkingService>.Instance);

        var chunks = await service.ChunkAsync($"# A\n\n{new string('x', 30)}\n\n# B\n\n{new string('y', 30)}", TestContext.Current.CancellationToken);

        Assert.Equal(["A", "B"], chunks.Select(c => c.HeadingPath));
    }
}
