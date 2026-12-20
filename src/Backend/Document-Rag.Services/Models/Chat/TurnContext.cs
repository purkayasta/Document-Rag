using Document_Rag.Services.Models.Retrieval;
using Document_Rag.Services.Models.Sessions;
using Document_Rag.Services.Retrieval;

namespace Document_Rag.Services.Models.Chat;

public sealed record TurnContext(string Text, IReadOnlyList<ChunkSearchResult> Chunks)
{
    public List<CitationInput> ToCitations() =>
        [.. Chunks
            .GroupBy(c => (c.DocumentId, c.FileName))
            .Select(g => new CitationInput(g.Key.DocumentId, g.Key.FileName,
                ChunkSelection.ToRelevance(g.Min(c => c.Distance))))
            .OrderByDescending(c => c.Relevance)];
}
