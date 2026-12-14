using Document_Rag.Services.Models;

namespace Document_Rag.Api.Dtos.Response;

public sealed record CitationResponse(long? DocumentId, string FileName, double Relevance);

public sealed record MessageResponse(long Id, MessageRole Role, string Content, DateTime CreatedAt,
    int? PromptTokens, int? CompletionTokens, IEnumerable<CitationResponse> Citations, int? SearchTokens);
