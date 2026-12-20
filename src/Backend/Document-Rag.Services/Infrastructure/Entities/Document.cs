namespace Document_Rag.Services.Infrastructure.Entities;

public class Document : BaseEntity
{
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public string MarkdownContent { get; set; } = string.Empty;
    public string? Summary { get; set; }
    /// <summary>Short facts about the document, one per line.</summary>
    public string? Facts { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = [];
    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public string? Error { get; set; }
    public DateTime? ProcessedAt { get; set; }
}
