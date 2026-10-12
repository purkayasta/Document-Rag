using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public sealed record RetrievalResult(IReadOnlyList<ChunkSearchResult> Chunks, int? SearchTokens);

public interface IRetrievalService
{
    /// <summary>Finds the chunks that best answer a question by combining vector and keyword search; empty when nothing is relevant.</summary>
    Task<RetrievalResult> RetrieveAsync(string question, CancellationToken cancellationToken = default);
}

public sealed class RetrievalService(
    IQueryEmbedder queryEmbedder,
    IVectorSearchService vectorSearch,
    IKeywordSearchService keywordSearch,
    ReciprocalRankFusion fusion,
    IOptions<RagOptions> ragOptions,
    ILogger<RetrievalService> logger) : IRetrievalService
{
    private const int CandidateMultiplier = 5;

    public async Task<RetrievalResult> RetrieveAsync(string question, CancellationToken cancellationToken = default)
    {
        var options = ragOptions.Value;
        var candidateLimit = options.TopK * CandidateMultiplier;

        var embedding = await queryEmbedder.EmbedQueryAsync(question, cancellationToken);

        // Sequential on purpose: both searches share one scoped DbContext.
        var vectorHits = await vectorSearch.SearchSimilarChunksAsync(embedding.Vector, candidateLimit, cancellationToken);
        var keywordHits = await keywordSearch.SearchChunksAsync(question, candidateLimit, cancellationToken);

        var fused = fusion.Fuse([vectorHits, keywordHits]);
        var chunks = ChunkSelection.Select(fused, options.RelevanceThreshold, options.MaxChunksPerDocument, options.TopK);

        logger.LogInformation("Retrieved {Kept} chunks from {Vector} vector and {Keyword} keyword candidates ({Fused} fused)",
            chunks.Count, vectorHits.Count, keywordHits.Count, fused.Count);
        return new RetrievalResult(chunks, embedding.InputTokens);
    }
}
