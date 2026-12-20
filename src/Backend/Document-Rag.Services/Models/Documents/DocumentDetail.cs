namespace Document_Rag.Services.Models.Documents;

public sealed record DocumentDetail(
    long Id,
    string FileName,
    int ChunkCount,
    DateTime CreatedAt,
    string Status,
    string? Error,
    DateTime? ProcessedAt);
