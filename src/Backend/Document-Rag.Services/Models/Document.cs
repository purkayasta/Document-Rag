using Pgvector;

namespace Document_Rag.Services.Models;

public class Document : BaseEntity
{
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;  // SHA-256 hex
    public string MarkdownContent { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];                // JSON array — Postgres native jsonb
    public Vector? TagsEmbedding { get; set; }                  // centroid of all tag embeddings → vector(768); null until tags generated
    public ICollection<DocumentChunk> Chunks { get; set; } = [];
}
