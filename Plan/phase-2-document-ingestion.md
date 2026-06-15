# Phase 2 — Document Ingestion Pipeline

## Goal
A working `POST /documents/upload` endpoint that: deduplicates by content hash, converts PDF/DOCX/TXT/MD to Markdown, chunks the content, generates embeddings via Microsoft.Extensions.AI + Ollama, and stores everything in SQL Server 2025. Deletion removes chunks and file via cascade.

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

## Sub-phase 2.2 — Chunking & embeddings

> **Delivers:** Markdown → ordered chunks, and the embedding-generation pattern used by ingestion. · **Depends on:** 2.1. · **Checkpoint:** a long Markdown string chunks into ~2000-char overlapping pieces; a batch of strings returns embeddings.

### 2.2.1 — Chunking service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/ChunkingService.cs`:

```csharp
public interface IChunkingService
{
    IReadOnlyList<string> Chunk(string markdown);
}
```

Configuration comes from `RagOptions` (ChunkSize = 2000 chars, ChunkOverlap = 400 chars).

**Algorithm:**
1. Split on markdown headers (`^#{1,3} ` lines) to get header-bounded sections
2. For each section larger than `ChunkSize`: split further on double newline (`\n\n`)
3. For any paragraph still larger than `ChunkSize`: split on sentence boundary (`. ` or `.\n`)
4. Accumulate chunks — when current chunk + next piece > `ChunkSize`, flush and start new chunk with a `ChunkOverlap`-character suffix of the previous chunk as prefix (overlap window)
5. Return ordered list of chunk strings

No LLM calls during chunking — purely string operations.

### 2.2.2 — Embedding generation (via Microsoft.Extensions.AI)

No separate service class needed — inject `IEmbeddingGenerator<string, Embedding<float>>` (registered in Phase 1 via SK Ollama connector) directly into the ingestion orchestrator.

```csharp
using Microsoft.Extensions.AI;

// Single embedding
ReadOnlyMemory<float> vector = await embeddingGenerator.GenerateEmbeddingVectorAsync(chunkText);

// Batch
GeneratedEmbeddings<Embedding<float>> embeddings = await embeddingGenerator.GenerateAsync(chunkTexts);
// each embeddings[i].Vector is a ReadOnlyMemory<float>; wrap with new SqlVector<float>(embeddings[i].Vector) for storage
```

Process chunks in batches of 5 to avoid overwhelming Ollama during large document ingestion.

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

        // 7. Chunk
        var chunks = chunkingService.Chunk(markdown);

        // 8. Embed in batches of 5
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
                    Embedding = new SqlVector<float>(embeddings[i].Vector)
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

Create `src/Backend/Document-Rag.Services/Services/TagGenerationService.cs`. After chunks are stored, generate document-level tags using the LLM. Tags are stored as a native `json` column directly on the `Document` row (SQL Server 2025 native `json` type, not `NVARCHAR(MAX)`). A single centroid embedding (average of all tag embeddings) is also stored on the `Document` row for semantic pre-filtering during search.

No separate table. EF Core 10 with `UseCompatibilityLevel(170)` maps `List<string>` to the native `json` column type automatically — the database engine validates JSON on every write, so malformed payloads are rejected at the DB level without any application-side validation.

```csharp
public class TagGenerationService(
    IChatClient chatClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator)
{
    public async Task<(List<string> Tags, SqlVector<float>? Centroid)> GenerateAsync(string markdown)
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

    private static SqlVector<float> ComputeCentroid(GeneratedEmbeddings<Embedding<float>> embeddings)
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
        return new SqlVector<float>(centroid);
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
POST /documents/upload
Content-Type: multipart/form-data
Body: file (IFormFile)
```

No query parameters needed. Same filename → always replaces. Same content → 409.

**Required in `Program.cs`:** ASP.NET Core's default Kestrel body size limit is 30 MB. Add this before `builder.Build()` so 50 MB uploads are not rejected with 413:
```csharp
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 52_428_800); // 50 MB
```

```csharp
app.MapPost("/documents/upload", async (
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
app.MapDelete("/documents/{id:guid}", async (
    Guid id,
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

---

## Verify Phase 2 Complete

- [ ] **(2.5)** Upload a PDF → `Documents` row exists, N `DocumentChunks` rows with non-null `Embedding` values
- [ ] **(2.3)** Upload the **exact same PDF** again → 409 "already indexed", DB unchanged
- [ ] **(2.3)** Upload an **updated version** of the same filename (different content) → old document + all its chunks removed, new document indexed, only 1 row in `Documents` for that filename
- [ ] **(2.1)** Upload DOCX, TXT, MD → each indexes successfully
- [ ] **(2.5)** Upload `.exe` → 400 Bad Request
- [ ] **(2.5)** `GET /documents` returns all uploaded docs with correct chunk counts
- [ ] **(2.5)** `DELETE /documents/{id}` removes Document row, all its chunks (verify 0 orphan chunks in DB), and the file from disk
- [ ] **(2.5)** After delete, old conversation messages that referenced that document's content are still readable
- [ ] **(2.4)** Query SSMS: `SELECT TOP 1 * FROM DocumentChunks` — `Embedding` column contains vector data
