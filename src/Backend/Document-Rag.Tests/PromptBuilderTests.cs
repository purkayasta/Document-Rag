using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Chat;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Models.Chat;
using Document_Rag.Services.Models.Ingestion;
using Document_Rag.Services.Models.Retrieval;
using Document_Rag.Services.Options;
using Document_Rag.Services.Retrieval;

namespace Document_Rag.Tests;

public sealed class PromptBuilderTests
{
    private static PromptBuilder CreateBuilder(int maxHistoryTokens = 3500) =>
        new(Options.Create(new RagOptions { MaxHistoryTokens = maxHistoryTokens }), NullLogger<PromptBuilder>.Instance);

    private static ChunkSearchResult Chunk(string file = "a.pdf", double? distance = 0.1, string? path = null,
        string content = "body", long documentId = 1) =>
        new(1, documentId, file, path, content, distance, KeywordHit: distance is null);

    private static Message Msg(MessageRole role, string content) => new() { Role = role, Content = content };

    [Fact]
    public void BuildTurnContext_NoChunks_ReturnsNull() =>
        Assert.Null(CreateBuilder().BuildTurnContext([]));

    [Theory]
    [InlineData(0.1, "directly answer")]
    [InlineData(0.2, "directly answer")]
    [InlineData(0.25, "are relevant")]
    [InlineData(0.35, "are relevant")]
    [InlineData(0.36, "loosely related")]
    [InlineData(0.9, "loosely related")]
    public void BuildTurnContext_PicksConfidenceFrameFromAverageDistance(double distance, string expected)
    {
        var context = CreateBuilder().BuildTurnContext([Chunk(distance: distance)]);

        Assert.Contains(expected, context!.Text);
    }

    [Fact]
    public void BuildTurnContext_KeywordOnlyChunks_UseTheKeywordFrame()
    {
        var context = CreateBuilder().BuildTurnContext([Chunk(distance: null)]);

        Assert.Contains("match the question's keywords", context!.Text);
    }

    [Fact]
    public void BuildTurnContext_IgnoresKeywordOnlyChunksWhenAveragingDistance()
    {
        var context = CreateBuilder().BuildTurnContext([Chunk(distance: 0.1), Chunk(distance: null)]);

        Assert.Contains("directly answer", context!.Text);
    }

    [Fact]
    public void BuildTurnContext_SingleSource_NamesIt()
    {
        var context = CreateBuilder().BuildTurnContext([Chunk("a.pdf"), Chunk("a.pdf")]);

        Assert.Contains("Answer based on: a.pdf.", context!.Text);
    }

    [Fact]
    public void BuildTurnContext_MultipleSources_ListsEachDistinctFileOnce()
    {
        var context = CreateBuilder().BuildTurnContext([Chunk("a.pdf"), Chunk("b.pdf"), Chunk("a.pdf")]);

        Assert.Contains("Synthesise information across these documents: a.pdf, b.pdf.", context!.Text);
    }

    [Fact]
    public void BuildTurnContext_LabelsChunksWithHeadingPathWhenPresent()
    {
        var context = CreateBuilder().BuildTurnContext(
            [Chunk("a.pdf", path: "H1 > H2"), Chunk("b.pdf", path: null), Chunk("c.pdf", path: "  ")]);

        Assert.Contains("--- [a.pdf > H1 > H2] ---", context!.Text);
        Assert.Contains("--- [b.pdf] ---", context.Text);
        Assert.Contains("--- [c.pdf] ---", context.Text);
    }

    [Fact]
    public void BuildTurnContext_KeepsChunkOrder()
    {
        var context = CreateBuilder().BuildTurnContext([Chunk(content: "FIRST"), Chunk(content: "SECOND")]);

        Assert.True(context!.Text.IndexOf("FIRST") < context.Text.IndexOf("SECOND"));
    }

    [Fact]
    public void BuildConversation_DropsOldestHistoryBeyondTheCharBudget()
    {
        // 10 tokens => 40 chars of history budget.
        var history = new[]
        {
            Msg(MessageRole.User, new string('a', 30)),
            Msg(MessageRole.Assistant, new string('b', 10)),
            Msg(MessageRole.User, new string('c', 10)),
        };

        var conversation = CreateBuilder(10).BuildConversation(history, new TurnContext("ctx", []), "q");

        Assert.Equal(3, conversation.Count);
        Assert.Equal(ChatRole.Assistant, conversation[0].Role);
        Assert.Equal(new string('b', 10), conversation[0].Text);
        Assert.Equal(ChatRole.User, conversation[1].Role);
    }

    [Fact]
    public void BuildConversation_MessageExactlyFillingTheBudget_IsKept()
    {
        var history = new[] { Msg(MessageRole.User, new string('a', 40)) };

        var conversation = CreateBuilder(10).BuildConversation(history, new TurnContext("ctx", []), "q");

        Assert.Equal(2, conversation.Count);
    }

    [Fact]
    public void BuildConversation_SingleMessageOverBudget_LeavesNoHistory()
    {
        var history = new[] { Msg(MessageRole.User, new string('a', 100)) };

        var conversation = CreateBuilder(10).BuildConversation(history, new TurnContext("ctx", []), "q");

        Assert.Single(conversation);
    }

    [Fact]
    public void BuildConversation_EndsWithContextGroundedUserQuestion()
    {
        var conversation = CreateBuilder().BuildConversation([], new TurnContext("CTX", []), "What is X?");

        var last = Assert.Single(conversation);
        Assert.Equal(ChatRole.User, last.Role);
        Assert.Equal("CTX\n\nQuestion: What is X?", last.Text);
    }

    [Fact]
    public void BuildConversation_KeepsHistoryInChronologicalOrder()
    {
        var history = new[] { Msg(MessageRole.User, "one"), Msg(MessageRole.Assistant, "two") };

        var conversation = CreateBuilder().BuildConversation(history, new TurnContext("ctx", []), "q");

        Assert.Equal(["one", "two"], conversation.Take(2).Select(m => m.Text));
    }

    [Fact]
    public void ToCitations_GroupsByDocumentUsingBestDistanceAndSortsByRelevance()
    {
        var context = new TurnContext("ctx",
        [
            Chunk("a.pdf", 0.3, documentId: 1),
            Chunk("a.pdf", 0.1, documentId: 1),
            Chunk("b.pdf", 0.5, documentId: 2),
            Chunk("c.pdf", null, documentId: 3),
        ]);

        var citations = context.ToCitations();

        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], citations.Select(c => c.FileName));
        Assert.Equal(0.9, citations[0].Relevance, 6);
        Assert.Equal(0.5, citations[1].Relevance, 6);
        Assert.Equal(ChunkSelection.KeywordOnlyRelevance, citations[2].Relevance);
    }

    [Fact]
    public void ToCitations_MixedKeywordAndVectorChunks_UsesTheVectorDistance()
    {
        var context = new TurnContext("ctx", [Chunk("a.pdf", null), Chunk("a.pdf", 0.4)]);

        var citation = Assert.Single(context.ToCitations());

        Assert.Equal(0.6, citation.Relevance, 6);
    }
}
