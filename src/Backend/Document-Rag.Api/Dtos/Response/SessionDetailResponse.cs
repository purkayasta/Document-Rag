namespace Document_Rag.Api.Dtos.Response;

public record SessionDetailResponse(
    long Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IEnumerable<MessageResponse> Messages);
