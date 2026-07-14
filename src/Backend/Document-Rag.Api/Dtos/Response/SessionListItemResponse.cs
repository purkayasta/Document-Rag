namespace Document_Rag.Api.Dtos.Response;

public record SessionListItemResponse(
    long Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MessageCount,
    string? LastMessage);
