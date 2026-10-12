namespace Document_Rag.Api.Dtos.Request;

public sealed record MessageRequest(string Content, string? Mode = null);
