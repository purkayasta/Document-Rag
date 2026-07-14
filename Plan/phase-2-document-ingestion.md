# Phase 2 — Document Ingestion Pipeline

## Goal
A working `POST /documents` endpoint that: deduplicates by content hash, converts PDF/DOCX/TXT/MD to Markdown, semantically chunks the content, generates embeddings via Microsoft.Extensions.AI + Ollama, and stores everything in PostgreSQL + pgvector. Deletion removes chunks and file via cascade.

---

## NuGet Packages to Add

Add to **Document-Rag.Services** project:

| Package | Purpose |
|---|---|
| `PdfPig` | Extract text from PDF files |
| `DocumentFormat.OpenXml` | Extract text from DOCX (Word) files |

Markdig is not needed for conversion — we only need it if we parse markdown structure for splitting, which we handle with simple string operations.

---

## Architecture Notes

All services in this phase go in `src/Backend/Document-Rag.Services/Services/`. The API project registers them via `ServiceCollectionExtensions` (Phase 1) and only contains endpoint handlers that call these services.

---

## Sub-phases

The ingestion pipeline built bottom-up: each primitive is usable on its own, then composed by the orchestrator, then exposed over HTTP.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **2.1 Hashing & conversion** | `FileHasher`, the four converters + `DocumentConverterService` | Phase 1, NuGet packages |
| **2.2 Chunking & embeddings** | `ChunkingService`, the embedding-generation pattern | 2.1 |
| **2.3 Storage & ingestion orchestrator** | `FileStorageService`, `DocumentIngestionService` | 2.1, 2.2 |
| **2.4 Tag generation** | `TagGenerationService` + ingestion wire-up | 2.3 |
| **2.5 Document endpoints** | upload / list / delete | 2.3, 2.4 |
| **2.6 Service registration** | DI wiring for everything above | 2.1–2.5 |

---

## Sub-phase 2.1 — Hashing & conversion

> **Delivers:** content hashing (for dedup) and PDF/DOCX/TXT/MD → Markdown conversion. · **Depends on:** Phase 1 + the PdfPig / OpenXml packages. · **Checkpoint:** each converter turns a sample file into Markdown; `DocumentConverterService` picks the right one by extension.

### 2.1.1 — Content hash utility (in Services project)

Create `src/Backend/Document-Rag.Services/Services/Helpers/FileHasher.cs`:

```csharp
public static class FileHasher
{
    public static string ComputeSha256(Stream stream)
    {
        stream.Position = 0;
        var hash = SHA256.HashData(stream);
        stream.Position = 0;
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
```

Called before any conversion work. If `Documents.ContentHash` already contains this value, return 409 immediately.

### 2.1.2 — Document converter service (in Services project)

Create interfaces and implementations in `src/Backend/Document-Rag.Services/Services/Converters/`:

Interface:
```csharp
public interface IDocumentConverter
{
    bool CanHandle(string extension);
    Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName);
}
```

**PdfConverter** (PdfPig)
- Open document with `PdfDocument.Open(stream)`
- Iterate pages → extract `page.GetWords()` → join into paragraphs
- Prefix with `# {fileName}` header
- Separate pages with `---` horizontal rule

**DocxConverter** (DocumentFormat.OpenXml)
- Open `WordprocessingDocument.Open(stream, false)`
- Walk `Body.Elements<Paragraph>()`
- Map paragraph style: Heading1 → `# `, Heading2 → `## `, Heading3 → `### `, default → plain text
- Join with `\n\n`

**PlainTextConverter**
- Read stream as string, return as-is (already readable markdown)

**MarkdownConverter**
- Passthrough — read stream and return content unchanged

Register all four in DI as `IEnumerable<IDocumentConverter>`. Create a `DocumentConverterService` that picks the right one by file extension (`.pdf`, `.docx`, `.txt`, `.md`).

---

## Sub-phase 2.2 — Semantic chunking & embeddings

> **Delivers:** Markdown → semantically-bounded ordered chunks, and the embedding-generation pattern used by ingestion. · **Depends on:** 2.1. · **Checkpoint:** a long Markdown string chunks at topic boundaries within each section, respecting min/max size guardrails; a batch of strings returns embeddings.

### 2.2.1 — Chunking service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/ChunkingService.cs`. Unlike fixed-size chunking, this needs the embedding generator — sentence embeddings are what locate the chunk boundaries — so the interface is async and takes it as a dependency:

```csharp
public interface IChunkingService
{
    Task<IReadOnlyList<string>> ChunkAsync(string markdown);
}
```

Configuration comes from `RagOptions` (`MinChunkChars` = 300, `MaxChunkChars` = 2500, `BreakpointPercentile` = 0.95). See "Chunking Strategy" in the overview for the full rationale.

**Algorithm:**
1. **Structural split** — split the markdown on headers (`^#{1,3} ` lines) into header-bounded sections. A chunk never spans two sections.
2. **Sentence split** — within each section, split into sentences (a simple regex on `. `, `! `, `? `, `\n` is sufficient; this doesn't need to be perfect, just consistent).
3. **Embed every sentence** in the section, batched, via `IEmbeddingGenerator<string, Embedding<float>>`.
4. **Compute breakpoints** — cosine distance between each pair of consecutive sentence embeddings within the section. Take the `BreakpointPercentile` (95th) of that section's own distance distribution as the cutoff; any consecutive pair at or above it is a breakpoint (topic shift).
5. **Group into candidate chunks** — sentences between breakpoints become one candidate chunk, in order.
6. **Enforce size guardrails** — merge any candidate chunk below `MinChunkChars` into an adjacent candidate; force-split (at the nearest sentence boundary) any candidate chunk above `MaxChunkChars`.
7. **Carry a 1-sentence overlap** — append the previous chunk's last sentence to the front of the next chunk, as a lightweight continuity aid (semantic grouping already minimizes boundary context loss, so no larger fixed overlap is used).
8. Return the ordered list of finished chunk strings (sentence embeddings are discarded — they only existed to find boundaries; see 2.2.2 for the embedding actually stored).

A section with only 1–2 sentences has no meaningful breakpoints — return it as a single chunk without computing distances.

No LLM calls during chunking — only embedding calls (the same `nomic-embed-text` model already used for retrieval).

### 2.2.2 — Embedding generation (via Microsoft.Extensions.AI)

Inject `IEmbeddingGenerator<string, Embedding<float>>` (registered in Phase 1) into both `ChunkingService` (for sentence-level breakpoint embeddings, 2.2.1) and the ingestion orchestrator (for the final per-chunk embedding that gets stored).

```csharp
using Microsoft.Extensions.AI;
using Pgvector;

// Single embedding
ReadOnlyMemory<float> vector = await embeddingGenerator.GenerateEmbeddingVectorAsync(text);

// Batch
GeneratedEmbeddings<Embedding<float>> embeddings = await embeddingGenerator.GenerateAsync(texts);
// each embeddings[i].Vector is a ReadOnlyMemory<float>; wrap with new Vector(embeddings[i].Vector.ToArray()) for storage
```

Two distinct embedding passes happen per document:
1. **Sentence-level embeddings** (inside `ChunkingService`, 2.2.1) — used only to find topic-shift boundaries, then discarded.
2. **Chunk-level embeddings** (in the orchestrator, below) — computed once per *finished* chunk, and this is what's stored in `DocumentChunks.Embedding` and actually retrieved at query time. Re-embedding the finished chunk (rather than reusing/averaging sentence embeddings) keeps the stored vector faithful to the exact text the LLM will see.

Process both passes in batches of 5 to avoid overwhelming Ollama during large document ingestion.

---

## Sub-phase 2.3 — Storage & ingestion orchestrator

> **Delivers:** file persistence and the core orchestrator that ties hashing → dedup → convert → store → chunk → embed together. · **Depends on:** 2.1, 2.2. · **Checkpoint:** `IngestAsync` on a sample file produces a `Documents` row + N `DocumentChunks` with embeddings; dedup and auto-replace behave per the table below.

### 2.3.1 — File storage service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/FileStorageService.cs`:

```csharp
public interface IFileStorageService
{
    Task<string> SaveAsync(IFormFile file, string hash);
    void Delete(string storedPath);
}
```

- Save to `{UploadPath}/{hash}_{sanitized_filename}` — using the hash in the filename avoids collisions
- Create the uploads directory if it does not exist
- `Delete` removes the file from disk; swallows `FileNotFoundException` (file already gone is not an error)

### 2.3.2 — Document ingestion orchestrator (in Services project)

Create `src/Backend/Document-Rag.Services/Services/DocumentIngestionService.cs`. This is the core business logic that orchestrates all the above services.

Three upload scenarios and how each is handled:

| Scenario | Hash match? | Filename match? | Result |
|---|---|---|---|
| Brand new file | No | No | Ingest normally |
| Exact duplicate (same content) | Yes | — | 409 — already indexed |
| Updated file (new content, same name) | No | Yes | Delete old → ingest new automatically |

Same filename always replaces — no flag needed. The only hard block is identical content (same hash), which means there is nothing new to index.

```csharp
public class DocumentIngestionService(
    AppDbContext db,
    DocumentConverterService converterService,
    IChunkingService chunkingService,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IFileStorageService fileStorage,
    IOptions<RagOptions> ragOptions)
{
    public async Task<Document> IngestAsync(IFormFile file)
    {
        // 1. Compute hash
        using var hashStream = file.OpenReadStream();
        var hash = FileHasher.ComputeSha256(hashStream);

        // 2. Guard: exact duplicate — same content, nothing new to index
        if (await db.Documents.AnyAsync(d => d.ContentHash == hash))
            throw new DuplicateDocumentException("This document is already indexed.");

        // 3. Same filename, different content — auto-replace
        var existing = await db.Documents.FirstOrDefaultAsync(d => d.FileName == file.FileName);
        if (existing is not null)
        {
            fileStorage.Delete(existing.StoredPath);
            db.Documents.Remove(existing);      // cascade deletes all its DocumentChunks
            await db.SaveChangesAsync();
        }

        // 4. Convert to markdown (DocumentConverterService selects the converter by file extension internally)
        using var convStream = file.OpenReadStream();
        var markdown = await converterService.ConvertToMarkdownAsync(convStream, file.FileName);

        // 5. Save file to disk
        var storedPath = await fileStorage.SaveAsync(file, hash);

        // 6. Save Document entity
        var document = new Document
        {
            FileName = file.FileName,
            StoredPath = storedPath,
            ContentHash = hash,
            MarkdownContent = markdown
        };
        db.Documents.Add(document);
        await db.SaveChangesAsync();

        // 7. Chunk semantically (chunkingService embeds every sentence internally to find topic breakpoints)
        var chunks = await chunkingService.ChunkAsync(markdown);

        // 8. Re-embed each finished chunk (not the sentence embeddings used to find boundaries) in batches of 5
        var allChunks = new List<DocumentChunk>();
        foreach (var batch in chunks.Chunk(5))
        {
            var embeddings = await embeddingGenerator.GenerateAsync(batch.ToList());
            for (var i = 0; i < batch.Length; i++)
            {
                allChunks.Add(new DocumentChunk
                {
                    DocumentId = document.Id,
                    ChunkIndex = allChunks.Count,
                    Content = batch[i],
                    Embedding = new Vector(embeddings[i].Vector.ToArray())
                });
            }
        }

        // 9. Bulk insert chunks
        db.DocumentChunks.AddRange(allChunks);
        await db.SaveChangesAsync();

        return document;
    }
}
```

> Tag generation (sub-phase 2.4) adds a step 10 to this method.

---

## Sub-phase 2.4 — Tag generation

> **Delivers:** LLM-generated document tags + a tag centroid embedding for semantic pre-filtering, wired into ingestion. · **Depends on:** 2.3. · **Checkpoint:** after ingestion, the `Documents` row has a `Tags` JSON array and a non-null `TagsEmbedding`; failure is non-fatal.

### 2.4.1 — Tag generation service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/TagGenerationService.cs`. After chunks are stored, generate document-level tags using the LLM. Tags are stored as a native `jsonb` column directly on the `Document` row. A single centroid embedding (average of all tag embeddings) is also stored on the `Document` row for semantic pre-filtering during search.

This is a one-shot utility call (not a multi-turn conversation), so it uses the raw `IChatClient` directly rather than the MAF agent — MAF's thread/conversation-state features (Phase 3) don't add anything here.

No separate table. EF Core 10 maps `List<string>` to the native `jsonb` column type automatically — the database engine validates JSON on every write, so malformed payloads are rejected at the DB level without any application-side validation.

```csharp
public class TagGenerationService(
    IChatClient chatClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator)
{
    public async Task<(List<string> Tags, Vector? Centroid)> GenerateAsync(string markdown)
    {
        var excerpt = markdown.Length > 2000 ? markdown[..2000] : markdown;

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a document tagging assistant. Generate 5-10 short, descriptive tags for the document excerpt. " +
                "Tags should be 1-3 words, lowercase, and diverse (cover different aspects of the content). " +
                "Return ONLY a valid JSON array of strings. Example: [\"quarterly revenue\",\"product roadmap\",\"Q3 2025\"]"),
            new(ChatRole.User, excerpt)
        };

        var result = await chatClient.GetResponseAsync(messages);
        var raw = string.IsNullOrWhiteSpace(result.Text) ? "[]" : result.Text.Trim();

        // phi4-mini often wraps the array in prose or markdown fences — extract the JSON array span
        var start = raw.IndexOf('[');
        var end = raw.LastIndexOf(']');
        if (start >= 0 && end > start) raw = raw[start..(end + 1)];

        List<string> tags;
        try { tags = JsonSerializer.Deserialize<List<string>>(raw) ?? []; }
        catch { tags = []; }

        if (tags.Count == 0) return ([], null);

        // Normalise tags
        tags = tags
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Select(t => t[..Math.Min(t.Length, 100)])
            .Distinct()
            .ToList();

        // Embed all tags in one batch, then average into a single centroid
        var embeddings = await embeddingGenerator.GenerateAsync(tags);
        var centroid = ComputeCentroid(embeddings);

        return (tags, centroid);
    }

    private static Vector ComputeCentroid(GeneratedEmbeddings<Embedding<float>> embeddings)
    {
        var dims = embeddings[0].Vector.Length;
        var centroid = new float[dims];
        foreach (var emb in embeddings)
        {
            var span = emb.Vector.Span;
            for (var i = 0; i < dims; i++)
                centroid[i] += span[i];
        }
        for (var i = 0; i < dims; i++)
            centroid[i] /= embeddings.Count;
        return new Vector(centroid);
    }
}
```

Add tag generation step to `DocumentIngestionService.IngestAsync()` after step 9 (bulk insert chunks):

```csharp
// 10. Generate tags + centroid embedding, write back to Document row
var (tags, centroid) = await tagGenerationService.GenerateAsync(markdown);
if (tags.Count > 0)
{
    document.Tags = tags;
    document.TagsEmbedding = centroid;
    await db.SaveChangesAsync();
}
```

Tags are non-critical — if tag generation fails, log a warning and continue. The document is fully indexed; tags just enhance search quality.

---

## Sub-phase 2.5 — Document endpoints

> **Delivers:** the three HTTP endpoints over the ingestion pipeline. · **Depends on:** 2.3, 2.4. · **Checkpoint:** upload returns 201 (or 409 on dup), list returns docs with chunk counts, delete cascades chunks + removes the file.

### 2.5.1 — Upload endpoint (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/DocumentEndpoints.cs`. The endpoint is thin — it just calls `DocumentIngestionService` (from Services project) and formats the HTTP response.

```
POST /documents
Content-Type: multipart/form-data
Body: file (IFormFile)
```

REST: creating a document resource is `POST /documents` (the collection), not an RPC-style `/documents/upload`. The multipart body carries the file; a successful create returns `201 Created` with a `Location` header pointing at the new resource.

No query parameters needed. Same filename → always replaces. Same content → 409.

**Required in `Program.cs`:** ASP.NET Core's default Kestrel body size limit is 30 MB. Add this before `builder.Build()` so 50 MB uploads are not rejected with 413:
```csharp
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 52_428_800); // 50 MB
```

```csharp
app.MapPost("/documents", async (
    IFormFile file,
    DocumentIngestionService ingestion) =>
{
    var allowed = new[] { ".pdf", ".docx", ".txt", ".md" };
    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

    if (!allowed.Contains(ext))
        return Results.BadRequest($"Unsupported file type '{ext}'. Allowed: {string.Join(", ", allowed)}");

    if (file.Length > 50 * 1024 * 1024)
        return Results.BadRequest("File exceeds 50 MB limit.");

    try
    {
        var doc = await ingestion.IngestAsync(file);
        return Results.Created($"/documents/{doc.Id}", new
        {
            doc.Id,
            doc.FileName,
            ChunkCount = doc.Chunks.Count,
            doc.CreatedAt
        });
    }
    catch (DuplicateDocumentException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});
```

Response (201 Created):
```json
{
  "id": "019675ab-...",
  "fileName": "report.pdf",
  "chunkCount": 24,
  "createdAt": "2026-06-15T10:00:00Z"
}
```

### 2.5.2 — List documents endpoint (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/DocumentEndpoints.cs`:

```
GET /documents
```

```csharp
app.MapGet("/documents", async (AppDbContext db) =>
{
    var docs = await db.Documents
        .Select(d => new
        {
            d.Id,
            d.FileName,
            ChunkCount = d.Chunks.Count(),
            d.Tags,
            d.CreatedAt
        })
        .OrderByDescending(d => d.CreatedAt)
        .ToListAsync();

    return Results.Ok(docs);
});
```

### 2.5.3 — Delete document endpoint (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/DocumentEndpoints.cs`:

```
DELETE /documents/{id}
```

```csharp
app.MapDelete("/documents/{id:long}", async (
    long id,
    AppDbContext db,
    IFileStorageService fileStorage) =>
{
    var doc = await db.Documents.FindAsync(id);
    if (doc is null) return Results.NotFound();

    fileStorage.Delete(doc.StoredPath);
    db.Documents.Remove(doc);           // cascade deletes all DocumentChunks via FK
    await db.SaveChangesAsync();

    return Results.NoContent();
});
```

Note: `db.Documents.Remove(doc)` is all that's needed — the `ON DELETE CASCADE` on `DocumentChunks.DocumentId` handles chunk removal at the DB level. EF Core will also issue delete commands for tracked chunks if they are loaded, but since we don't eagerly load `.Chunks` here, the cascade does the work.

**Existing conversation messages are not affected** — answers are stored as plain text in the `Messages` table and have no FK relationship with documents.

---

## Sub-phase 2.6 — Service registration

> **Delivers:** DI wiring for every service in this phase. · **Depends on:** 2.1–2.5. · **Checkpoint:** the app resolves `DocumentIngestionService` and all collaborators at startup.

### 2.6.1 — Register services in ServiceCollectionExtensions

Add to `src/Backend/Document-Rag.Services/ServiceCollectionExtensions.cs` (in the `AddApplicationServices` method):

```csharp
// Services — Phase 2
services.AddScoped<IChunkingService, ChunkingService>();
services.AddScoped<DocumentConverterService>();
services.AddScoped<IFileStorageService, FileStorageService>();
services.AddScoped<DocumentIngestionService>();
services.AddScoped<TagGenerationService>();
services.AddScoped<IEnumerable<IDocumentConverter>>(sp => new IDocumentConverter[]
{
    new PdfConverter(),
    new DocxConverter(),
    new PlainTextConverter(),
    new MarkdownConverter()
});
```

This is the only place where services are wired up. Any new project (CLI, background job, etc.) just calls `AddApplicationServices` and everything is ready.

---

## Error Handling Summary

| Scenario | Response |
|---|---|
| Unsupported file extension | 400 Bad Request |
| File > 50 MB | 400 Bad Request |
| Exact duplicate (same content hash) | 409 Conflict — "already indexed" |
| Same filename, different content | Auto-replace — no error |
| Ollama unreachable during embedding | 503 Service Unavailable |
| Converter fails to parse document | 422 Unprocessable Entity |
