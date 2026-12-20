namespace Document_Rag.Services.Models.Sessions;

public sealed record CitationInput(long? DocumentId, string FileName, double Relevance);
