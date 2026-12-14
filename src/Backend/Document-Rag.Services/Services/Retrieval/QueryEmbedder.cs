using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public sealed record QueryEmbedding(ReadOnlyMemory<float> Vector, int? InputTokens);

public interface IQueryEmbedder
{
    /// <summary>Embeds a search query, adding the model's query prefix.</summary>
    Task<QueryEmbedding> EmbedQueryAsync(string query, CancellationToken cancellationToken = default);
}

public sealed class QueryEmbedder(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IOptions<AiOptions> aiOptions) : IQueryEmbedder
{
    public async Task<QueryEmbedding> EmbedQueryAsync(string query, CancellationToken cancellationToken = default)
    {
        var result = await embeddingGenerator.GenerateAsync([aiOptions.Value.EmbeddingQueryPrefix + query], cancellationToken: cancellationToken);
        return new QueryEmbedding(result[0].Vector, (int?)result.Usage?.InputTokenCount);
    }
}
