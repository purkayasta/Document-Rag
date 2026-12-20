namespace Document_Rag.Services.Models.Retrieval;

/// <summary>
/// A chunk found by a search. <paramref name="Distance"/> is the raw cosine distance, set only when a vector
/// search found the chunk; <paramref name="KeywordHit"/> is set when a full-text search found it.
/// </summary>
public sealed record ChunkSearchResult(
    long ChunkId,
    long DocumentId,
    string FileName,
    string? HeadingPath,
    string Content,
    double? Distance,
    bool KeywordHit);
