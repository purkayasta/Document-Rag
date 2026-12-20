namespace Document_Rag.Services.Models.Ingestion;

public sealed record PdfPageWords(double Width, IReadOnlyList<PdfWord> Words);
