using Pgvector;

namespace Document_Rag.Services.Infrastructure.Entities;

public class DocumentChunk : BaseEntity
{
    public long DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public string? HeadingPath { get; set; }
    public string Content { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;
}
