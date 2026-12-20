namespace Document_Rag.Services.Models.Retrieval;

public sealed record QueryEmbedding(ReadOnlyMemory<float> Vector, int? InputTokens);
