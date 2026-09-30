using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public interface IVectorSearchService
{
    /// <summary>Finds the document chunks most similar to the given query embedding, closest first.</summary>
    Task<IReadOnlyList<ChunkSearchResult>> SearchSimilarChunksAsync(ReadOnlyMemory<float> queryEmbedding, CancellationToken cancellationToken = default);
}

public sealed class VectorSearchService(AppDbContext db, IOptions<RagOptions> ragOptions, ILogger<VectorSearchService> logger) : IVectorSearchService
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchSimilarChunksAsync(ReadOnlyMemory<float> queryEmbedding, CancellationToken cancellationToken = default)
    {
        var opts = ragOptions.Value;
        var queryVector = new Vector(queryEmbedding);

        var matchedDocIds = await db.Documents
            .Where(d => d.TagsEmbedding != null)
            .Select(d => new { d.Id, Distance = d.TagsEmbedding!.CosineDistance(queryVector) })
            .Where(x => x.Distance <= opts.TagMatchThreshold)
            .OrderBy(x => x.Distance)
            .Take(10)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var query = db.DocumentChunks.AsQueryable();
        if (matchedDocIds.Count > 0)
            query = query.Where(c => matchedDocIds.Contains(c.DocumentId));

        var results = await query
            .OrderBy(c => c.Embedding.CosineDistance(queryVector))
            .Take(opts.TopK)
            .Select(c => new ChunkSearchResult(
                c.Content,
                c.DocumentId,
                c.Document.FileName,
                c.Embedding.CosineDistance(queryVector)))
            .ToListAsync(cancellationToken);

        logger.LogInformation("Tag-matched {DocCount} docs; returning {ChunkCount} chunks", matchedDocIds.Count, results.Count);
        return results;
    }
}

public sealed record ChunkSearchResult(string Content, long DocumentId, string FileName, double Distance);
