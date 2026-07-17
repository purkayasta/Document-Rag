# Domain Model

All entities inherit `BaseEntity`: `Id (long)`, `CreatedAt`, `UpdatedAt` (auto-stamped in
`AppDbContext.SaveChanges`, `CreatedAt` never overwritten on update).

## Entities

- **Document** — `FileName`, `StoredPath`, `ContentHash` (SHA-256, unique — dedup key),
  `MarkdownContent` (converted text), `Tags` (`List<string>`, stored `jsonb`),
  `TagsEmbedding` (`vector(768)?`, nullable centroid used for coarse pre-filtering),
  `Status` (`DocumentStatus`), `Error` (`string?`), `ProcessedAt` (`DateTime?`).
- **DocumentChunk** — `DocumentId` FK, `ChunkIndex`, `Content`, `Embedding` (`vector(768)`,
  non-null — every chunk always has an embedding by the time it's persisted).
- **DocumentStatus** enum — `Pending, Processing, Completed, Failed`.
- **Session** — `Title` (default `"New Conversation"`).
- **Message** — `SessionId` FK, `Role` (`MessageRole`), `Content`, `PromptTokens (int?)`,
  `CompletionTokens (int?)`.
- **MessageRole** enum — `User, Assistant`, mapped to a **native Postgres enum**
  `rag.message_role` (not a string column).

## Relationships

```mermaid
erDiagram
    Document ||--o{ DocumentChunk : "has many (cascade delete)"
    Session ||--o{ Message : "has many (cascade delete)"

    Document {
        long Id PK
        string FileName
        string StoredPath
        string ContentHash UK
        string MarkdownContent
        jsonb Tags
        vector768 TagsEmbedding "nullable"
        string Status
        string Error "nullable"
        datetime ProcessedAt "nullable"
    }
    DocumentChunk {
        long Id PK
        long DocumentId FK
        int ChunkIndex
        string Content
        vector768 Embedding "NOT NULL"
    }
    Session {
        long Id PK
        string Title
    }
    Message {
        long Id PK
        long SessionId FK
        enum Role "user | assistant"
        string Content
        int PromptTokens "nullable"
        int CompletionTokens "nullable"
    }
```

Note there is **no relationship between `Session` and `Document`** — RAG retrieval always
searches across the entire document corpus per query; it is not scoped to a session or
conversation. Every chat turn re-retrieves fresh context globally.

## Schema conventions

- Postgres schema: `rag` (not `public`).
- Table names are singular (`Document`, not `Documents`) — set by
  `BaseEntityConfiguration<T>`.
- `Id` columns are `GENERATED ALWAYS AS IDENTITY` (identity-always, not identity-by-default
  — the app can never manually insert an explicit ID).
- Two HNSW (`vector_cosine_ops`) indexes: `IX_Document_TagsEmbedding`,
  `IX_DocumentChunk_Embedding`. See
  [07-design-decisions.md](07-design-decisions.md#hnsw-vs-ivfflat) for why HNSW.
- Unique index `UX_Document_ContentHash` enforces content-hash dedup at the database
  level, not just in application code.
