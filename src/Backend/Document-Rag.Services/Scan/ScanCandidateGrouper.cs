using Document_Rag.Services.Models.Retrieval;
using Document_Rag.Services.Models.Scan;
using Document_Rag.Services.Retrieval;

namespace Document_Rag.Services.Scan;

/// <summary>Turns scan search hits into one candidate per document. Pure.</summary>
public static class ScanCandidateGrouper
{
    /// <summary>
    /// Groups relevant chunks (rank order) by document, keeping up to <paramref name="maxSnippets"/> per document,
    /// then appends documents that only matched at document level, using their summary and facts as the snippet.
    /// </summary>
    public static IReadOnlyList<ScanCandidate> Group(
        IReadOnlyList<ChunkSearchResult> rankedChunks,
        IReadOnlyList<DocumentSearchResult> documentMatches,
        double relevanceThreshold,
        int maxSnippets)
    {
        var candidates = rankedChunks
            .Where(c => ChunkSelection.PassesRelevanceFloor(c, relevanceThreshold))
            .GroupBy(c => (c.DocumentId, c.FileName))
            .Select(g => new ScanCandidate(
                g.Key.DocumentId,
                g.Key.FileName,
                [.. g.Take(maxSnippets).Select(ToSnippet)],
                g.Min(c => c.Distance)))
            .ToList();

        var known = candidates.Select(c => c.DocumentId).ToHashSet();
        candidates.AddRange(documentMatches
            .Where(d => !known.Contains(d.DocumentId))
            .Select(d => new ScanCandidate(d.DocumentId, d.FileName, [ToSnippet(d)], BestDistance: null)));

        return candidates;
    }

    private static string ToSnippet(ChunkSearchResult chunk) =>
        string.IsNullOrWhiteSpace(chunk.HeadingPath) ? chunk.Content : $"[{chunk.HeadingPath}]\n{chunk.Content}";

    private static string ToSnippet(DocumentSearchResult document) =>
        $"Summary: {document.Summary}\nFacts:\n{document.Facts}";
}
