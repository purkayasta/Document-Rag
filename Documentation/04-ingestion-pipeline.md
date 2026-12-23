# Ingestion Pipeline

Upload is deliberately split into a fast synchronous accept step and a slow asynchronous
processing step, decoupled by an in-process queue. Processing gives every chunk the context
of its document before it is embedded.

```mermaid
flowchart TD
    A[Client uploads file] --> B["AcceptAsync (sync, on request thread)"]
    B --> B1[SHA-256 hash file]
    B1 --> B2{"Same hash already stored?"}
    B2 -->|yes| B3[409 Duplicate]
    B2 -->|no| B4[Save bytes to disk]
    B4 --> B5[(Insert Document row<br/>Status = Pending)]
    K -->|Completed with chunks| B6["Delete older documents<br/>with the same file name"]
    B5 --> C["Enqueue doc id<br/>DocumentQueue (Channel&lt;long&gt;)"]
    C --> D["DocumentProcessingWorker<br/>(BackgroundService, single reader)"]
    D --> E[ProcessAsync]
    E --> F["DocumentConverterService<br/>pdf / docx / txt / md → markdown"]
    F --> G["ChunkingService<br/>MarkdownBlockParser → ChunkPacker<br/>chunks + heading path"]
    G --> H["DocumentEnricher<br/>summary + facts (best-effort)"]
    H --> I["ChunkEmbeddingTextBuilder<br/>file name + summary + heading path + text"]
    I --> J["Embed in batches of 5"]
    J --> K[(Save DocumentChunk rows)]
    K --> L[(Status = Completed / Failed + Error)]
    L -.->|"manual retry (Failed → Pending)"| E
```

## Accept step (`DocumentEndpoints` + `DocumentIngestionService.AcceptAsync`)

Runs synchronously on the upload request:
1. The endpoint handler (`DocumentEndpoints.cs`) rejects unsupported extensions and files
   over 15MB (**400**) before calling into the service, so unusable uploads never reach the
   ingestion service or touch disk.
2. `AcceptAsync` hashes the file (SHA-256).
3. If a stored document already has that hash, the upload is rejected (**409** "This document
   is already indexed.").
4. Save the file to disk (`FileStorageService`, path = `{hash}_{guid}_{sanitizedName}`; the
   GUID means a losing concurrent upload can never delete the winner's file).
5. Insert the `Document` row as `Pending`. If two identical uploads race, the unique
   `ContentHash` index rejects the second: its stored file is removed and it also surfaces as
   a **409**; any other save failure also removes the file.
6. Return immediately — the client gets a fast **201** (`{ id, fileName, status }`) without
   waiting for conversion/chunking/enrichment/embedding; the endpoint then enqueues the id.

## Processing step (`DocumentProcessingWorker` + `ProcessAsync`)

Runs off the request thread, one document at a time (single-reader channel), in a fresh
DI scope per document. `ProcessAsync` first flips the row to `Processing` and deletes any
`DocumentChunk` rows already belonging to the document, so a retry never leaves orphaned or
duplicate chunks. Then:

- **Convert** — `DocumentConverterService` dispatches by extension to one of four
  `IDocumentConverter` implementations:
  - `PdfConverter` reads word positions with PdfPig and hands them to `PdfLayout`, a pure
    function that groups words into lines, lines into paragraphs in reading order, detects
    headings by font size relative to the body text, handles one two-column layout, and
    separates pages with `---`.
  - `DocxConverter` (OpenXml) emits `#`–`######` headings, list items and tables.
  - `PlainTextConverter` and `MarkdownConverter` pass text through.

  Conversion failures are wrapped in `DocumentConversionException` and recorded on the
  document (`Status = Failed`, `Error` set) rather than crashing the worker.
- **No text → Failed** — when chunking yields no chunks (a scanned, image-only PDF; an empty
  file), the document is marked `Failed` with "No text could be extracted…" and a Warning is
  logged. Enrichment and embedding are skipped, and an older version of the same file stays
  searchable. It counts as a failure in `IngestionMetrics`.
- **Chunk** — by the document's own structure (see below). Pure string processing, zero
  model calls.
- **Enrich** (best-effort) — one pass that describes the whole document: a 2–3 sentence
  summary and up to 20 short facts (see below).
- **Embed with context** — each chunk is embedded as `Document: {file name}`,
  `Summary: {summary}`, `Section: {heading path}`, then the chunk text, preceded by
  `Ai:EmbeddingDocumentPrefix` (`ChunkEmbeddingTextBuilder`), in batches of 5
  (`EmbeddingBatchSize`) via `qwen3-embedding:4b` (1536-dim). Each batch has a 2-minute limit;
  a batch that does not finish fails the document with a timeout error, so a hung model call
  cannot block the queue. The stored `Content` stays the raw chunk text, so citations and
  prompts stay clean.
- **Finalize** — save the chunks and set `Status = Completed` (with `ProcessedAt` set,
  `Error` cleared), or `Failed` with `Error` = the exception message if any required step
  threw. The failure is written with a direct `UPDATE`, so a save that failed is not repeated
  and cannot leave the document in `Processing`. Each stage is logged (markdown length, chunk
  count, total elapsed ms).
- **Replace older versions** — when the document finishes (it always has at least one chunk), older
  documents with the same file name are deleted in the same save that stores its chunks, then
  their files are removed. Until then, including when processing fails, the old version stays
  searchable.

### Structure-aware chunking (`ChunkingService`)

Two separate pure classes. `MarkdownBlockParser` turns markdown into blocks — headings
(levels 1–6), paragraphs, lists (continuation lines stay with their item), tables and fenced
code (backtick or tilde, closed or not) — normalising line endings and dropping blank lines
and thematic breaks. `ChunkPacker` then packs the blocks:

- **Small documents stay whole.** If everything fits in `MaxChunkChars` (2500) it becomes one
  chunk with no heading path.
- **Sections.** Otherwise each heading starts a section and every chunk carries its heading
  path (`H1 > H2 > H3`); a same-or-higher-level heading resets the path.
- **Packing and overlap.** Blocks are packed up to `MaxChunkChars`. Overlap happens only
  inside a section: the previous chunk's last unit is carried into the next one when it is
  short (a fifth of the max or less) and the pair still fits.
- **Merging small chunks.** A chunk under `MinChunkChars` (300) is merged with its neighbour
  when the result still fits; a merge across sections keeps only the heading prefix the two
  share. A short final chunk folds into the previous one.
- **Oversized blocks** are split only when a single block exceeds the max: paragraphs on
  sentence boundaries, lists per item, tables per row (header and separator repeated in every
  piece), code per line (fences re-added to every piece). A single token longer than the
  budget is hard-cut, so nothing loops forever.

Both limits are `Rag:` config keys (`RagOptions`).

### Enrichment (`DocumentEnricher`)

- Uses the keyed enrichment `IChatClient`: `Ai:EnrichmentModel` (`qwen3.5:4b-mlx` as shipped),
  or the chat model when that is empty. Temperature 0, JSON reply `{ summary, facts[] }`. Nothing in the prompt is
  domain-specific.
- Long documents are cut into windows of 8000 characters (at most 10 — text past 80,000
  characters is not summarised); each window is described separately, one extra call merges
  the partial summaries, and facts are merged, de-duplicated case-insensitively and capped
  at 20.
- Each model call has a 5-minute limit; a call that does not finish is skipped like an
  invalid reply.
- **It never fails the document.** An invalid reply, timeout or model error produces an empty
  summary and no facts, a logged warning, and the document still completes. Retrieval works
  without enrichment; it is only a quality boost.

## Manual retry

`POST /documents/{id}/retry` (`DocumentService.RetryDocumentAsync`) lets a user re-trigger
processing for a `Failed` document from the UI: it resets `Status` to `Pending`, clears
`Error`, and the endpoint re-enqueues the document id onto the same `DocumentQueue` the
initial upload uses. No-ops (**404**) for documents that don't exist or aren't currently
`Failed`. Because `ProcessAsync` clears stale chunks first, a retry cleanly redoes the whole
convert/chunk/enrich/embed pipeline rather than appending to leftover state. There is no
re-index endpoint: to rebuild a document under new settings, delete it and upload it again.

## Crash recovery and metrics

- On startup, `DocumentProcessingWorker` re-enqueues any document still `Pending` or
  `Processing` from a previous run — a process crash mid-ingestion doesn't silently
  strand a document. The same applies to a graceful shutdown (Ctrl+C): the interrupted
  document stays `Processing` and is picked up on the next start. Documents are re-enqueued in
  upload order.
- `IngestionMetrics` keeps a rolling window of the last 20 outcomes and logs an error if
  the failure ratio hits ≥30% over at least 5 samples — a canary for "the converter/model
  is broken," not per-document alerting. Exposed via `GET /documents/stats`.
- Every step in `AcceptAsync`/`ProcessAsync` takes a `CancellationToken`, propagated from
  the originating HTTP request (accept) or the worker's own stopping token (processing).

**Limits:** scanned PDFs and images are unsupported (no OCR) — they end up `Failed` with a "No text could be extracted" error; PDF layout detection is
heuristic (one gutter, no complex tables); the enrichment model must return valid JSON to
contribute anything.
