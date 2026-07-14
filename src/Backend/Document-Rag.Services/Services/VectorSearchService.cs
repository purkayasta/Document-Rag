using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

// Two-step pgvector similarity search:
//   1. Semantic tag expansion — documents whose tag centroid is close to the query become a pre-filter set.
//   2. Chunk search — scoped to that set if any matched, otherwise global across all documents.
// Both steps use .CosineDistance() (pgvector's <=> operator), fully parameterized, HNSW-index friendly.
public class VectorSearchService(AppDbContext db, IOptions<RagOptions> ragOptions, ILogger<VectorSearchService> logger)
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchAsync(Vector queryVector)
    {
        var opts = ragOptions.Value;

        var matchedDocIds = await db.Documents
            .Where(d => d.TagsEmbedding != null)
            .Select(d => new { d.Id, Distance = d.TagsEmbedding!.CosineDistance(queryVector) })
            .Where(x => x.Distance <= opts.TagMatchThreshold)
            .OrderBy(x => x.Distance)
            .Take(10)
            .Select(x => x.Id)
            .ToListAsync();

        var query = db.DocumentChunks.AsQueryable();
        if (matchedDocIds.Count > 0)
            query = query.Where(c => matchedDocIds.Contains(c.DocumentId));

        var results = await query
            .Select(c => new ChunkSearchResult(
                c.Content,
                c.Document.FileName,
                c.ChunkIndex,
                c.Embedding.CosineDistance(queryVector)))
            .OrderBy(r => r.Distance)
            .Take(opts.TopK)
            .ToListAsync();

        logger.LogInformation("Tag-matched {DocCount} docs; returning {ChunkCount} chunks", matchedDocIds.Count, results.Count);
        return results;
    }
}

// Distance is the cosine distance from CosineDistance() (double).
public record ChunkSearchResult(string Content, string FileName, int ChunkIndex, double Distance);
