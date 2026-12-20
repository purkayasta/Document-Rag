using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models.Retrieval;

namespace Document_Rag.Services.Retrieval;

public interface IVectorSearchService
{
    /// <summary>Finds up to <paramref name="limit"/> chunks closest to the query embedding, closest first. No relevance filtering.</summary>
    Task<IReadOnlyList<ChunkSearchResult>> SearchSimilarChunksAsync(ReadOnlyMemory<float> queryEmbedding, int limit, CancellationToken cancellationToken = default);
}

public sealed class VectorSearchService(AppDbContext db) : IVectorSearchService
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchSimilarChunksAsync(ReadOnlyMemory<float> queryEmbedding, int limit, CancellationToken cancellationToken = default)
    {
        var queryVector = new Vector(queryEmbedding);

        var rows = await db.DocumentChunks
            .OrderBy(c => c.Embedding.CosineDistance(queryVector))
            .Take(limit)
            .Select(c => new
            {
                c.Id,
                c.DocumentId,
                c.Document.FileName,
                c.HeadingPath,
                c.Content,
                Distance = c.Embedding.CosineDistance(queryVector)
            })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new ChunkSearchResult(r.Id, r.DocumentId, r.FileName, r.HeadingPath, r.Content, r.Distance, KeywordHit: false))];
    }
}
