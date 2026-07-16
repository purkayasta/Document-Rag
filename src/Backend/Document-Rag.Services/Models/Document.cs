using Pgvector;

namespace Document_Rag.Services.Models;

public class Document : BaseEntity
{
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public string MarkdownContent { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];
    public Vector? TagsEmbedding { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = [];
    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public string? Error { get; set; }
    public DateTime? ProcessedAt { get; set; }
}
