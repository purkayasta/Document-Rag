# Document-Rag — System Design Overview

## What We're Building

A local RAG (Retrieval-Augmented Generation) system where users upload documents, the system indexes them as vector embeddings, and users can ask questions in a multi-turn chat interface. All AI processing runs locally via Ollama — no external API calls, no cloud dependencies.

---

## Technology Stack

| Layer | Technology | Reason |
|---|---|---|
| Backend | .NET 10 — ASP.NET Core Minimal API | Requested |
| Frontend | React 19 + Vite + shadcn/ui (Tailwind v4) | Requested; shadcn for components + CSS-variable theming (light/dark) |
| Database | SQL Server 2025 (Docker) | Native `VECTOR` type + `VECTOR_DISTANCE`, native `json` type — no separate vector DB needed (DiskANN `VECTOR_SEARCH` available as a future scaling step) |
| ORM | EF Core 10 | First-class SQL Server 2025 support; `UseCompatibilityLevel(170)` unlocks native `json` type, and `SqlVector<float>` + `EF.Functions.VectorDistance` map the native `vector` type |
| Migrations | DbUp | Plain SQL scripts embedded in a dedicated console project; run automatically as a Docker service on every `docker-compose up` |
| AI Abstraction | Microsoft.Extensions.AI + OllamaSharp | `IChatClient` (streaming chat) + `IEmbeddingGenerator` (embeddings); OllamaSharp implements both natively. Swap provider without changing business logic |
| Embeddings | Ollama — `nomic-embed-text` (768 dims) | Local, fast, strong English retrieval quality (~500MB VRAM) |
| LLM | Ollama — `phi4-mini` | ~2.3GB VRAM (Q4); Microsoft-built for precise instruction following — critical for RAG accuracy |
| File Storage | Local filesystem (`./uploads`) | MVP scope |
| Containerization | Docker Compose | SQL Server 2025 + API in containers; Ollama runs on host with GPU |
| GUID strategy | `Guid.CreateVersion7()` | Sequential/time-ordered — better SQL Server B-tree clustering than random v4 |
| Caching | `IDistributedCache` (in-memory → Redis-ready) | Reduces GPU load by caching embeddings and vector search results |

---

## Key Design Decisions

### Why Microsoft.Extensions.AI over Semantic Kernel (or raw HttpClient)?
- `IChatClient` (chat + streaming) and `IEmbeddingGenerator<string, Embedding<float>>` (embeddings) — unified, provider-agnostic interfaces; swap Ollama for any provider without touching business logic
- Streaming built-in via `IAsyncEnumerable<ChatResponseUpdate>` — no manual NDJSON parsing
- `OllamaSharp.OllamaApiClient` implements both interfaces natively, so no Semantic Kernel is needed. We use none of SK's orchestration (Kernel, plugins, planners, agents), so it would be dead weight. MEAI also supports function calling if that's ever required.
- Registration via MEAI DI helpers: `services.AddChatClient(...)` / `services.AddEmbeddingGenerator(...)`

### Why SQL Server 2025 for vectors?
- Native `VECTOR(768)` column type, queried in EF Core 10 via `EF.Functions.VectorDistance('cosine', …)`
- **MVP uses exact KNN** — `VECTOR_DISTANCE` + `ORDER BY` + `TOP K`. At this scale (one local user, modest document count) brute-force exact search is fast and simplest. DiskANN-powered `VECTOR_SEARCH` for approximate nearest-neighbour is available as a future scaling step if the chunk count grows large.
- Native `json` column type (with `UseCompatibilityLevel(170)`) — DB validates JSON on write
- No separate vector database to operate or keep in sync

### Why `phi4-mini` for the LLM?
- Fits in ~2.3GB VRAM (Q4 quantized) — both models together use ~2.8GB on a 4GB GPU
- Microsoft built it specifically for precise instruction adherence — the most important property for RAG (the model must stay within the provided context and not fabricate)
- 128K context window — handles large retrieved chunk sets without truncation

**4GB GPU model pairing:**
| Model | VRAM | Role |
|---|---|---|
| `nomic-embed-text` | ~500MB | Embeddings |
| `phi4-mini` (Q4) | ~2.3GB | Chat / RAG |
| **Total** | **~2.8GB** | Comfortable on 4GB |

---

## Chunking & RAG Parameters

| Parameter | Value | Notes |
|---|---|---|
| Chunk size | ~2000 chars (~500 tokens) | `nomic-embed-text` max is 8192 tokens; smaller chunks = more precise retrieval |
| Chunk overlap | ~400 chars (~100 tokens) | Prevents context loss at boundaries |
| Split order | headers → paragraphs → sentences | Never splits mid-sentence |
| Top-K | 5 | 5 × 500 tokens ≈ 2500 tokens injected context; configurable |
| Relevance threshold | 0.5 (cosine distance) | Chunks above this are discarded before the LLM call |
| Tag match threshold | 0.3 (cosine distance) | Documents above this are excluded from the tag pre-filter |

---

## Document Lifecycle

### Upload
1. Compute SHA-256 hash of the raw file bytes
2. **Same hash exists** → `409 Conflict` — identical content already indexed, nothing new to add
3. **Same filename exists, different hash** → auto-replace: delete old document (cascade removes all its chunks), index the new file
4. **New file** → ingest normally

### Delete
- All `DocumentChunks` removed via `ON DELETE CASCADE`
- `Document` row removed
- File deleted from local filesystem
- **Existing conversation messages are NOT affected** — answers are already stored as plain text in `Messages`; old conversations remain readable

---

## Infrastructure: Docker Compose

```
docker-compose up
  ├── sqlserver   mcr.microsoft.com/mssql/server:2025-latest
  │     volume:   sqlserver_data → /var/opt/mssql  (persistent)
  │     port:     1433:1433
  │     health:   sqlcmd SELECT 1 every 10s
  ├── migrator    DbUp console app — runs embedded SQL scripts, exits 0 on success
  │     depends:  sqlserver (waits for healthy)
  │     restart:  on-failure (retries if SQL Server not yet accepting connections)
  └── api         .NET 10, built from src/Backend/Document-Rag.Api/Dockerfile
        port:     5000:8080
        depends:  migrator (waits for service_completed_successfully)
        env:      ConnectionStrings, Ollama__BaseUrl=http://host.docker.internal:11434
```

Ollama runs on the **host machine** — GPU passthrough into Docker containers is complex and unreliable. The API container reaches it via `host.docker.internal:11434`.

---

## Database Schema

### `Documents`
| Column | Type | Notes |
|---|---|---|
| Id | UNIQUEIDENTIFIER | PK, `Guid.CreateVersion7()` |
| FileName | NVARCHAR(500) | Original uploaded filename |
| StoredPath | NVARCHAR(1000) | Path on local filesystem |
| ContentHash | NVARCHAR(64) | SHA-256 hex — unique index, used for dedup |
| MarkdownContent | NVARCHAR(MAX) | Full converted markdown |
| Tags | json | Native SQL Server 2025 json type — `List<string>` auto-generated tags e.g. `["quarterly revenue","Q3 2025"]` |
| TagsEmbedding | VECTOR(768) | Centroid (average) of all tag embeddings — used for semantic document pre-filtering |
| CreatedAt | DATETIME2 | Upload timestamp |

### `DocumentChunks`
| Column | Type | Notes |
|---|---|---|
| Id | UNIQUEIDENTIFIER | PK, `Guid.CreateVersion7()` |
| DocumentId | UNIQUEIDENTIFIER | FK → Documents **ON DELETE CASCADE** |
| ChunkIndex | INT | Order within document |
| Content | NVARCHAR(MAX) | ~500 token chunk of the document |
| Embedding | VECTOR(768) | Chunk embedding for similarity search |
| CreatedAt | DATETIME2 | |

### `Sessions`
| Column | Type | Notes |
|---|---|---|
| Id | UNIQUEIDENTIFIER | PK, `Guid.CreateVersion7()` |
| Title | NVARCHAR(500) | Auto-generated from first message |
| CreatedAt | DATETIME2 | |
| UpdatedAt | DATETIME2 | Updated on each new message |

### `Messages`
| Column | Type | Notes |
|---|---|---|
| Id | UNIQUEIDENTIFIER | PK, `Guid.CreateVersion7()` |
| SessionId | UNIQUEIDENTIFIER | FK → Sessions **ON DELETE CASCADE** |
| Role | NVARCHAR(20) | `user` or `assistant` |
| Content | NVARCHAR(MAX) | Message text |
| CreatedAt | DATETIME2 | |

---

## Document Ingestion Flow

```
Upload File
    │
    ▼
Compute SHA-256 hash of raw bytes
    │  Same hash found  → 409 Conflict (already indexed)
    │  Same filename found, different hash → delete old doc + cascade chunks → continue
    │  New file → continue
    ▼
Detect type: PDF / DOCX / TXT / MD
    │
    ▼
Convert to Markdown
    │  PDF   → PdfPig: extract text per page → structured MD
    │  DOCX  → DocumentFormat.OpenXml: headings + paragraphs → MD
    │  TXT   → wrap as-is
    │  MD    → passthrough
    │
    ▼
Save file to ./uploads/<hash>_<sanitized_filename>
Save Document row (FileName, StoredPath, ContentHash, MarkdownContent)
    │
    ▼
Chunk the markdown
    │  Split: headers → paragraphs → sentences
    │  ~2000 chars/chunk, 400 char overlap
    │
    ▼
Embed chunks in batches of 5
    │  IEmbeddingGenerator<string,Embedding<float>> → Ollama nomic-embed-text → SqlVector<float>(768)
    │
    ▼
Bulk insert DocumentChunks with VECTOR(768) embeddings
    │
    ▼
Generate tags via phi4-mini
    │  Input: first 2000 chars of markdown
    │  Output: JSON array of 5-10 descriptive tags
    │
    ▼
Embed each tag → average all embeddings → SqlVector<float>(768) centroid
    │
    ▼
Update Document row: Tags (json), TagsEmbedding (VECTOR(768))
Invalidate distributed search cache
```

## RAG Query Flow

```
User sends message
    │
    ▼
Save user Message to DB
    │
    ▼
Embed question via IEmbeddingGenerator → Ollama nomic-embed-text → SqlVector<float>(768)
    │
    ▼
Semantic tag pre-filtering
    │  VECTOR_DISTANCE on Documents.TagsEmbedding
    │  Distance < 0.3 → collect matching Document IDs as filter set
    │  No match → filter set empty → search all documents
    │
    ▼
VECTOR_DISTANCE on DocumentChunks — TOP 5, cosine ASC
    │  Filter set non-empty → WHERE DocumentId IN (filter set)
    │  Filter set empty     → no WHERE clause
    │
    ▼
Dynamic prompt builder
    │  Discard chunks with distance > 0.5 (relevance threshold)
    │  Zero chunks survive → save canned "no information" message, return immediately (no LLM call)
    │  Build system message dynamically:
    │    • confidence framing (avg distance: direct / relevant / loosely related)
    │    • single-doc vs multi-doc synthesis instruction
    │    • mandatory citation rule [Source: filename]
    │    • follow-up awareness (conversation history present)
    │  Inject context block (chunks ordered most-relevant-first)
    │  Inject last 10 conversation turns
    │
    ▼
IChatClient.GetStreamingResponseAsync()
    │  → Ollama phi4-mini streams tokens via NDJSON
    │  → yields IAsyncEnumerable<ChatResponseUpdate>
    │
    ▼
Stream each token as SSE event → frontend
    data: {"type":"token","content":"..."}
    │
    ▼
Save assembled assistant Message to DB
Update Session.UpdatedAt
Send: data: {"type":"done","messageId":"..."}
Fire-and-forget: auto-generate session title (first exchange only)
```

---

## Hallucination Mitigation (no model size increase)

| Technique | Where |
|---|---|
| Relevance threshold — discard weak chunks | `PromptBuilder` |
| No-context short-circuit — skip LLM if no chunks pass | `PromptBuilder` returns null |
| Position-aware ordering — most relevant chunk first | Chunks sorted ASC by distance |
| Dynamic confidence framing | System message built from avg distance |
| Mandatory source citation per claim | Hard rule in system prompt |
| Hard context boundary — "no training data" | Hard rule in system prompt |
| Semantic tag pre-filtering — scope to relevant docs first | `VectorSearchService` |
| All thresholds tunable via config | `appsettings.json` `Rag` section |

---

## Caching Strategy (Phase 7)

All caching uses `IDistributedCache` — in-memory now, swap to Redis by changing one line in `Program.cs`.

| Cache | Key | Expiry | What it avoids |
|---|---|---|---|
| Embedding cache | SHA-256 of question text | 1 hour | Ollama embedding call for repeated questions |
| Search result cache | SHA-256 of embedding + document version | 5 min sliding | SQL vector search for same question |

Both caches are invalidated (via a version token bump) on every document upload or delete. LLM responses are not cached — conversation history changes every turn.

---

## API Surface

| Method | Path | Description |
|---|---|---|
| GET | /health | DB + Ollama connectivity check |
| POST | /documents/upload | Upload and index a document |
| GET | /documents | List all documents with tags |
| DELETE | /documents/{id} | Delete document, chunks, and file |
| GET | /sessions | List all sessions (sidebar) |
| POST | /sessions | Create new session |
| GET | /sessions/{id} | Get session + messages |
| PATCH | /sessions/{id} | Rename session |
| DELETE | /sessions/{id} | Delete session + messages |
| POST | /sessions/{id}/messages | Send message — streams SSE response |
| GET | /sessions/{id}/messages | Get messages only |
| GET | /logs/stream | Live log stream (SSE) |
| GET | /logs | Recent logs since a cursor (polling) |

---

## Project Structure

```
Document-Rag/
├── Plan/
├── docker-compose.yml
└── src/
    ├── Backend/
    │   ├── Document-Rag.Migrator/          ← DbUp console app — runs SQL scripts on startup
    │   │   ├── Scripts/
    │   │   │   ├── Tables/
    │   │   │   │   └── 0001_InitialSchema.sql
    │   │   │   └── Indexes/
    │   │   │       └── 0002_Indexes.sql
    │   │   ├── Dockerfile
    │   │   └── Program.cs
    │   │
    │   ├── Document-Rag.Services/          ← Core business logic (reusable)
    │   │   ├── Services/
    │   │   │   ├── Converters/
    │   │   │   │   ├── IDocumentConverter.cs
    │   │   │   │   ├── PdfConverter.cs
    │   │   │   │   ├── DocxConverter.cs
    │   │   │   │   ├── PlainTextConverter.cs
    │   │   │   │   └── MarkdownConverter.cs
    │   │   │   ├── DocumentConverterService.cs
    │   │   │   ├── ChunkingService.cs
    │   │   │   ├── TagGenerationService.cs
    │   │   │   ├── DocumentIngestionService.cs
    │   │   │   ├── VectorSearchService.cs
    │   │   │   ├── PromptBuilder.cs
    │   │   │   └── FileStorageService.cs
    │   │   ├── Models/
    │   │   │   ├── Document.cs
    │   │   │   ├── DocumentChunk.cs
    │   │   │   ├── Session.cs
    │   │   │   └── Message.cs
    │   │   ├── Options/
    │   │   │   ├── OllamaOptions.cs
    │   │   │   ├── FileStorageOptions.cs
    │   │   │   └── RagOptions.cs
    │   │   ├── Infrastructure/
    │   │   │   └── AppDbContext.cs
    │   │   └── ServiceCollectionExtensions.cs   ← DI registration
    │   │
    │   └── Document-Rag.Api/               ← HTTP API only
    │       ├── Endpoints/
    │       │   ├── DocumentEndpoints.cs
    │       │   ├── SessionEndpoints.cs
    │       │   └── HealthEndpoints.cs
    │       ├── Dockerfile
    │       └── Program.cs
    │
    └── Frontend/
        └── document-rag-ui/
            ├── src/
            │   ├── pages/         ← route targets (routing lives here)
            │   ├── layouts/       ← RootLayout (sidebar + Outlet)
            │   ├── components/    ← reusable, standalone, presentational (+ ui/ shadcn primitives)
            │   ├── hooks/         ← reusable logic (call services)
            │   ├── services/      ← one module per resource: documentService, sessionService, messageService (+ http.ts)
            │   ├── lib/           ← cn() util
            │   └── routes.tsx     ← createBrowserRouter table
            ├── components.json    ← shadcn config
            └── vite.config.ts     ← Tailwind plugin + @ alias + /api proxy
```

**Why separate projects?**
- **Services**: Contains all business logic, models, database, and configuration. Can be reused by API, CLI, background jobs, or any other interface.
- **API**: Thin HTTP layer that only maps endpoints to service calls. Minimal logic, just request/response handling.

---

## Phases

| Phase | Scope |
|---|---|
| 1 | Backend foundation — .NET 10 minimal API, EF Core 10 + SQL Server 2025, Docker Compose, SK wiring, health check |
| 2 | Document ingestion — upload, dedup, auto-replace, converters, chunking, embeddings, tags, cascade delete |
| 3 | RAG query pipeline — tag-aware vector search, dynamic prompt builder, SK streaming, SSE |
| 4 | Conversation history — session CRUD, message persistence, auto-title |
| 5 | Frontend — React 19 + Vite + shadcn/ui (Tailwind v4), chat UI, session sidebar, document upload panel, light/dark theming |
| 6 | LogStreaming — Serilog + rolling file logs, live SSE `/logs` stream, frontend `/logs` page + nav, app-wide instrumentation |
| 7 | Caching — `IDistributedCache` over embeddings + search; version-token invalidation |
