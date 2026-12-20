namespace Document_Rag.Services.Models.Retrieval;

public sealed record RetrievalResult(IReadOnlyList<ChunkSearchResult> Chunks, int? SearchTokens);
