using Document_Rag.Services.Models.Ingestion;
using Document_Rag.Services.Models.Retrieval;

namespace Document_Rag.Services.Retrieval;

/// <summary>Merges several ranked chunk lists into one using Reciprocal Rank Fusion. Pure.</summary>
public sealed class ReciprocalRankFusion
{
    private const int RankConstant = 60;

    /// <summary>
    /// Scores each chunk as the sum of 1 / (60 + rank) over the lists it appears in and returns the chunks best first.
    /// A chunk found by several lists keeps its smallest vector distance and its keyword-hit flag; ties keep first-seen order.
    /// </summary>
    public IReadOnlyList<ChunkSearchResult> Fuse(IReadOnlyList<IReadOnlyList<ChunkSearchResult>> rankedLists)
    {
        var merged = new Dictionary<long, (ChunkSearchResult Chunk, double Score, int Order)>();

        foreach (var list in rankedLists)
        {
            for (var rank = 0; rank < list.Count; rank++)
            {
                var chunk = list[rank];
                var contribution = 1.0 / (RankConstant + rank + 1);

                merged[chunk.ChunkId] = merged.TryGetValue(chunk.ChunkId, out var seen)
                    ? (Combine(seen.Chunk, chunk), seen.Score + contribution, seen.Order)
                    : (chunk, contribution, merged.Count);
            }
        }

        return [.. merged.Values.OrderByDescending(m => m.Score).ThenBy(m => m.Order).Select(m => m.Chunk)];
    }

    private static ChunkSearchResult Combine(ChunkSearchResult a, ChunkSearchResult b) =>
        a with
        {
            Distance = a.Distance is { } da && b.Distance is { } db ? Math.Min(da, db) : a.Distance ?? b.Distance,
            KeywordHit = a.KeywordHit || b.KeywordHit
        };
}
