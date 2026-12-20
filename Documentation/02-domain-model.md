# Domain Model

Entities live in `Document-Rag.Services/Infrastructure/Entities/`. All inherit `BaseEntity`: `Id (long)`, `CreatedAt`, `UpdatedAt` (auto-stamped in
`AppDbContext.SaveChanges`/`SaveChangesAsync`, `CreatedAt` never overwritten on update;
both also default to `now()` at the database level).

## Entities

- **Document** — `FileName`, `StoredPath`, `ContentHash` (SHA-256, unique — dedup key),
  `MarkdownContent` (converted text), `Summary` (2–3 sentences, nullable) and `Facts` (up to
  20 short statements, one per line, nullable) — both written by document enrichment and
  empty when enrichment failed — `Status` (`DocumentStatus`, stored as a string), `Error`
  (`string?`), `ProcessedAt` (`DateTime?`).
- **DocumentChunk** — `DocumentId` FK, `ChunkIndex`, `HeadingPath` (the section the chunk
  sits under, e.g. `Experience > Acme`; null when the document has no headings or fits in one
  chunk), `Content` (the raw chunk text — the *embedded* text additionally carries the file
  name, summary and heading path, see [04-ingestion-pipeline.md](04-ingestion-pipeline.md)),
  `Embedding` (`vector(1536)`, non-null — every chunk always has an embedding by the time it's
  persisted).
- **DocumentStatus** enum — `Pending, Processing, Completed, Failed`.
- **Session** — `Title` (default `"New Conversation"`, also a DB default). Replaced by an
  LLM-generated title via `SessionService.GenerateTitleAsync` (`POST /sessions/{id}/title`)
  once the session has at least 4 messages and still carries the default title.
- **Message** — `SessionId` FK, `Role` (`MessageRole`), `Content`, `PromptTokens (int?)`,
  `CompletionTokens (int?)`, `SearchTokens (int?)` (embedding-call token usage for the
  question), `Citations` (`List<MessageCitation>`, one per source document surfaced in the
  answer).
- **MessageCitation** — `MessageId` FK, `DocumentId (long?)` (`SetNull` on document
  delete — a citation survives its source document being removed), `FileName`,
  `Relevance (double)` (`1 - cosine distance` of the closest matching chunk from that
  document; `0.5` for a document found only by keyword search, which has no distance).
- **MessageRole** enum — `User, Assistant`, mapped to a **native Postgres enum**
  `rag.message_role` (not a string column).

## Relationships

```mermaid
erDiagram
    Document ||--o{ DocumentChunk : "has many (cascade delete)"
    Session ||--o{ Message : "has many (cascade delete)"
    Message ||--o{ MessageCitation : "has many (cascade delete)"
    Document |o--o{ MessageCitation : "referenced by (SetNull on delete)"

    Document {
        long Id PK
        string FileName
        string StoredPath
        string ContentHash UK
        string MarkdownContent
        string Summary "nullable"
        string Facts "nullable, one per line"
        string Status
        string Error "nullable"
        datetime ProcessedAt "nullable"
    }
    DocumentChunk {
        long Id PK
        long DocumentId FK
        int ChunkIndex
        string HeadingPath "nullable"
        string Content
        vector1536 Embedding "NOT NULL"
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
        int SearchTokens "nullable"
    }
    MessageCitation {
        long Id PK
        long MessageId FK
        long DocumentId FK "nullable, SetNull on delete"
        string FileName
        double Relevance
    }
```

Note there is **no relationship between `Session` and `Document`** — retrieval always
searches across the entire document corpus per query; it is not scoped to a session or
conversation. Every chat turn re-retrieves fresh context globally.

## Schema conventions

- Postgres schema: `rag` (not `public`) — `AppDbContext.Schema`.
- Table names are singular (`Document`, not `Documents`) — each configuration's
  `TableName`, applied by `BaseEntityConfiguration<T>`.
- Foreign keys are explicitly named: `FK_DocumentChunk_Document`, `FK_Message_Session`,
  `FK_MessageCitation_Message`, `FK_MessageCitation_Document`.
- `Id` columns are `GENERATED ALWAYS AS IDENTITY` (identity-always, not identity-by-default
  — the app can never manually insert an explicit ID).
- One HNSW (`vector_cosine_ops`) index, `IX_DocumentChunk_Embedding`. See
  [07-design-decisions.md](07-design-decisions.md#hnsw-vs-ivfflat) for why HNSW.
- Two GIN full-text indexes, created with raw SQL in the migration (EF has no
  expression-index API for `to_tsvector`): `IX_DocumentChunk_Search` over `HeadingPath` +
  `Content` and `IX_Document_Search` over `FileName` + `Summary` + `Facts`, both with the
  `'english'` configuration. The expressions live in `FullTextSearch`, and the keyword queries
  in `KeywordSearchService` must stay identical to them so Postgres can use the indexes.
- Unique index `UX_Document_ContentHash` enforces content-hash dedup at the database
  level, not just in application code.
