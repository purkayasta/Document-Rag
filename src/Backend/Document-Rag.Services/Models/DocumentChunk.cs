using Pgvector;

namespace Document_Rag.Services.Models;

public class DocumentChunk : BaseEntity
{
    public long DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;   // mapped to vector(768)
}
