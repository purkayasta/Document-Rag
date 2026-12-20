namespace Document_Rag.Services.Models.Sessions;

public sealed record SessionSummary(
    long Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MessageCount,
    string? LastAssistantPreview);
