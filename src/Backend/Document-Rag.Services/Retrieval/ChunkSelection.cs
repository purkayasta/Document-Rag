using Document_Rag.Services.Models.Retrieval;

namespace Document_Rag.Services.Retrieval;

/// <summary>Post-fusion selection rules shared by search and scan. Pure.</summary>
public static class ChunkSelection
{
    /// <summary>Relevance reported for a chunk that only a keyword search found and so has no vector distance.</summary>
    public const double KeywordOnlyRelevance = 0.5;

    /// <summary>A chunk is relevant when its vector distance is within the threshold or a keyword search found it.</summary>
    public static bool PassesRelevanceFloor(ChunkSearchResult chunk, double threshold) =>
        chunk.KeywordHit || chunk.Distance <= threshold;

    public static double ToRelevance(double? distance) => distance is { } d ? 1 - d : KeywordOnlyRelevance;

    /// <summary>Keeps the relevant chunks in rank order, at most <paramref name="maxPerDocument"/> per document and <paramref name="topK"/> overall.</summary>
    public static IReadOnlyList<ChunkSearchResult> Select(
        IEnumerable<ChunkSearchResult> rankedChunks, double threshold, int maxPerDocument, int topK)
    {
        var perDocument = new Dictionary<long, int>();
        var selected = new List<ChunkSearchResult>();

        foreach (var chunk in rankedChunks.Where(c => PassesRelevanceFloor(c, threshold)))
        {
            perDocument.TryGetValue(chunk.DocumentId, out var count);
            if (count >= maxPerDocument) continue;

            perDocument[chunk.DocumentId] = count + 1;
            selected.Add(chunk);
            if (selected.Count == topK) break;
        }

        return selected;
    }
}
