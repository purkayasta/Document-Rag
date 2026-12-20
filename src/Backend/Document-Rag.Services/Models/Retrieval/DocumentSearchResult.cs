namespace Document_Rag.Services.Models.Retrieval;

public sealed record DocumentSearchResult(long DocumentId, string FileName, string? Summary, string? Facts);
