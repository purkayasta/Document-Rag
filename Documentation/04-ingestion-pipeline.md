# Ingestion Pipeline

Upload is deliberately split into a fast synchronous accept step and a slow asynchronous
processing step, decoupled by an in-process queue.

```mermaid
flowchart TD
    A[Client uploads file] --> B["AcceptAsync (sync, on request thread)"]
    B --> B1[SHA-256 hash file]
    B1 --> B2{Hash already exists?}
    B2 -->|yes| B3[409 Duplicate]
    B2 -->|no| B4[Save bytes to disk]
    B4 --> B5[(Insert Document row<br/>Status = Pending)]
    B5 --> C["Enqueue doc id<br/>DocumentQueue (Channel&lt;long&gt;)"]
    C --> D["DocumentProcessingWorker<br/>(BackgroundService, single reader)"]
    D --> E[ProcessAsync]
    E --> F["DocumentConverterService<br/>→ pdf/docx/txt/md → markdown text"]
    F --> G["ChunkingService<br/>header split → sentence split →<br/>greedy pack → merge small → 1-sentence overlap"]
    G --> H["Embed each chunk<br/>(batched x5, nomic-embed-text)"]
    H --> I[(Save DocumentChunk rows)]
    E --> J["TagGenerationService (best-effort)<br/>LLM → 5-10 tags → embed each → average = centroid"]
    J --> K[(Document.Tags jsonb<br/>Document.TagsEmbedding vector768)]
    E --> L[(Document.Status = Completed / Failed + Error)]
```

## Accept step (`DocumentEndpoints` + `DocumentIngestionService.AcceptAsync`)

Runs synchronously on the upload request:
1. The endpoint handler (`DocumentEndpoints.cs`) rejects unsupported extensions and files
   over 15MB before calling into the service, so unusable uploads never reach the
   ingestion service or touch disk.
2. `AcceptAsync` hashes the file (SHA-256) and rejects if the hash already exists (dedup by
   content, not filename) — enforced both in code and by a unique DB index, so a race
   between two concurrent uploads of the same file still can't produce duplicate rows.
3. If a document with the *same filename* (different content) exists, it's replaced — its
   stored file and row (chunks cascade) are deleted before the new upload is saved.
4. Save the file to disk (`FileStorageService`, path = `{hash}_{sanitizedName}`).
5. Insert the `Document` row as `Pending` and return immediately — the client gets a fast
   201 (`{ id, fileName, status }`) without waiting for conversion/chunking/embedding; the
   endpoint then enqueues the id. A duplicate surfaces as **409** via
   `ExceptionHandlingMiddleware`.

## Processing step (`DocumentProcessingWorker` + `ProcessAsync`)

Runs off the request thread, one document at a time (single-reader channel), in a fresh
DI scope per document. `ProcessAsync` first flips the row to `Processing`:

- **Clear stale chunks** — any `DocumentChunk` rows already belonging to the document are
  deleted before conversion starts, making `ProcessAsync` safe to re-run on a document that
  previously indexed (e.g. via retry below) without leaving orphaned or duplicate chunks.
- **Convert** — `DocumentConverterService` dispatches by extension to one of four
  `IDocumentConverter` implementations: `PdfConverter` (PdfPig), `DocxConverter`
  (OpenXml, maps heading styles to `#`/`##`/`###`), `PlainTextConverter`,
  `MarkdownConverter` (pass-through). Conversion failures are wrapped in
  `DocumentConversionException` and recorded on the document (`Status = Failed`, `Error`
  set) rather than crashing the worker.
- **Chunk** — split by markdown headers (`#`–`###`), then sentences, greedily pack to
  `MaxChunkChars` (default 2500), merge chunks under `MinChunkChars` (default 300) forward
  (a short tail folds into the previous chunk), 1-sentence overlap between consecutive
  chunks within a section. Pure string processing — zero embedding calls. Both limits are
  `Rag:` config keys (`RagOptions`).
- **Embed** — chunks are embedded in batches of 5 (`EmbeddingBatchSize`) via
  `nomic-embed-text` (768-dim), saved as `DocumentChunk` rows.
- **Tag** (best-effort, failure here doesn't fail the whole document) —
  `TagGenerationService` asks the chat LLM for 5–10 tags (JSON array) from the first 2000
  characters, normalizes them (trimmed, lowercased, ≤100 chars, distinct), embeds each tag, and averages them into a single centroid vector stored on
  `Document.TagsEmbedding`. This centroid powers the coarse pre-filter at query time (see
  [05-rag-query-pipeline.md](05-rag-query-pipeline.md)).
- **Finalize** — `Status = Completed` (with `ProcessedAt` set, `Error` cleared), or
  `Failed` with `Error` = the exception message if any required step threw. Each stage is
  logged (markdown length, chunk count, total elapsed ms).

## Manual retry

`POST /documents/{id}/retry` (`DocumentService.RetryDocumentAsync`) lets a user re-trigger
processing for a `Failed` document from the UI: it resets `Status` to `Pending`, clears
`Error`, and the endpoint re-enqueues the document id onto the same `DocumentQueue` the
initial upload uses. No-ops (**404**) for documents that don't exist or aren't currently
`Failed`. Because `ProcessAsync` clears stale chunks first (see above), a retry cleanly
redoes the whole convert/chunk/embed/tag pipeline rather than appending to leftover state.

## Crash recovery and metrics

- On startup, `DocumentProcessingWorker` re-enqueues any document still `Pending` or
  `Processing` from a previous run — a process crash mid-ingestion doesn't silently
  strand a document.
- `IngestionMetrics` keeps a rolling window of the last 20 outcomes and logs an error if
  the failure ratio hits ≥30% over at least 5 samples — a canary for "the converter/LLM
  is broken," not per-document alerting. Exposed via `GET /documents/stats`.
- Every step in `AcceptAsync`/`ProcessAsync` takes a `CancellationToken`, propagated from
  the originating HTTP request (accept) or the worker's own stopping token (processing).
