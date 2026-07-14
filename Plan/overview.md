# Document-Rag — System Design Overview

## What We're Building

A local RAG (Retrieval-Augmented Generation) system where users upload documents, the system indexes them as vector embeddings, and users can ask questions in a multi-turn chat interface. All AI processing runs locally via Ollama — no external API calls, no cloud dependencies.

---

## Technology Stack

| Layer | Technology | Reason |
|---|---|---|
| Backend | .NET 10 — ASP.NET Core Minimal API | Requested |
| Frontend | React 19 + Vite + shadcn/ui (Tailwind v4) | Requested; shadcn for components + CSS-variable theming (light/dark); minimal dependencies, memoized rendering to keep streaming smooth |
| Database | PostgreSQL 16 + `pgvector` (Docker) | Open-source, native `vector` column type, HNSW approximate-NN index available from day one (no staged "exact KNN now, ANN later" story needed), native `jsonb` |
| ORM | EF Core 10 | `Npgsql.EntityFrameworkCore.PostgreSQL` provider + `Pgvector.EntityFrameworkCore` maps the `vector` column type; `.CosineDistance()` translates to pgvector's `<=>` operator |
| Migrations | DbUp (Postgres) | Plain SQL scripts embedded in a dedicated console project; run automatically as a Docker service on every `docker-compose up` |
| AI Abstraction | Microsoft.Extensions.AI + Microsoft Agent Framework (MAF) + Microsoft.Extensions.AI.Ollama | `IChatClient`/`IEmbeddingGenerator` (MEAI) give provider-agnostic chat + embeddings; MAF's `ChatClientAgent` + `AgentThread` sit on top for conversation-state management, streaming, and a middleware pipeline (caching/telemetry) — without SK's heavier Kernel/plugin/planner surface we don't need |
| Embeddings | Ollama — `nomic-embed-text` (768 dims) | Local, fast, strong English retrieval quality (~500MB VRAM); also used per-sentence during semantic chunking |
| LLM | Ollama — `phi4-mini` | ~2.3GB VRAM (Q4); Microsoft-built for precise instruction following — critical for RAG accuracy |
| File Storage | Local filesystem (`./uploads`) | MVP scope |
| Containerization | Docker Compose | Postgres + API (+ Grafana/Loki/Alloy for logs) in containers; Ollama runs on host with GPU |
| Primary keys | `BIGINT` identity (`GENERATED ALWAYS AS IDENTITY`) | DB-generated incremental IDs — sequential, compact, best B-tree locality; assigned by Postgres, never the app |
| Caching | `IDistributedCache` (in-memory → Redis-ready) | Reduces GPU load by caching embeddings and vector search results |
| Observability | OpenTelemetry Logging (OTLP) → Grafana Loki + Grafana | Vendor-neutral log pipeline; same OTLP data path could carry traces/metrics later for free — replaces a Serilog-specific sink model |

---

## Key Design Decisions

### Why Microsoft.Extensions.AI + Microsoft Agent Framework over Semantic Kernel (or raw HttpClient)?
- `IChatClient` (chat + streaming) and `IEmbeddingGenerator<string, Embedding<float>>` (embeddings) — unified, provider-agnostic interfaces; swap Ollama for any provider without touching business logic
- Streaming built-in via `IAsyncEnumerable<ChatResponseUpdate>` — no manual NDJSON parsing
- `Microsoft.Extensions.AI.Ollama`'s `OllamaChatClient` and `OllamaEmbeddingGenerator` implement the MEAI interfaces natively — first-party Microsoft connector (prerelease); it's what MAF's own Ollama docs use, and the same `IChatClient` is what MAF's agent wrapper builds on (`CreateAIAgent` — see Phase 1)
- **Microsoft Agent Framework (MAF)** sits directly on top of MEAI's `IChatClient` — `chatClient.CreateAIAgent(instructions: …)` wraps it into a `ChatClientAgent`, and `AgentThread` becomes the stateful container for a conversation's turns. This replaces the hand-rolled "load N messages, trim to a token budget" logic with a framework-managed thread, and gives us a middleware pipeline (for caching, logging, telemetry) around every agent run for free.
- We still use none of Semantic Kernel's Kernel/plugin/planner surface — MAF is the lighter, agent-first successor, and RAG retrieval stays our own code (MAF has no retrieval primitive); vector search results are injected as per-turn context alongside the user's message, not as a tool call.
- MAF is under active development (preview-stage APIs) — pin the exact package version and confirm method names (`CreateAIAgent`, `AgentThread` serialization, `RunStreamingAsync`) against what's installed, the same way the previous MEAI DI helper names had to be confirmed.

### Why PostgreSQL + pgvector for vectors?
- Native `vector(768)` column type via the `pgvector` extension, queried in EF Core 10 through `Pgvector.EntityFrameworkCore`'s `.CosineDistance()` — translates to pgvector's `<=>` operator
- **HNSW index from day one** — unlike SQL Server's "exact KNN now, DiskANN later" staging, pgvector's HNSW approximate-NN index is available immediately and is cheap to add via `CREATE INDEX ... USING hnsw (embedding vector_cosine_ops)`. At this scale (one local user, modest document count) it's just as fast as exact search, with no future migration needed if the corpus grows.
- Native `jsonb` column type for `Documents.Tags` — DB validates JSON on write, same guarantee as SQL Server's `json` type
- Open-source, Docker-native, no license/edition considerations — no separate vector database to operate or keep in sync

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

Chunking is **semantic**, not fixed-size: markdown headers are hard section boundaries (context-aware, never crossed), then within each section, sentences are grouped by meaning — a chunk boundary is placed wherever consecutive sentences stop being topically similar. See "Chunking Strategy" below for the full algorithm.

| Parameter | Value | Notes |
|---|---|---|
| Hard boundary | Markdown headers (`^#{1,3} `) | Sections never merge across a header — keeps citations meaningful |
| Breakpoint signal | Cosine distance between consecutive sentence embeddings | A distance above the breakpoint threshold = topic shift = cut here |
| Breakpoint threshold | 95th percentile of a section's own distance distribution | Adaptive per document — no single global "magic number" cosine cutoff |
| Min chunk size | ~300 chars | Below this, merge with the neighboring chunk — avoids tiny, low-context fragments |
| Max chunk size | ~2500 chars (~600 tokens) | Hard ceiling — a chunk is force-split at the best available sentence boundary if semantic grouping alone would exceed it (`nomic-embed-text` max is 8192 tokens, so this is a quality, not a limit, guardrail) |
| Overlap | 1 trailing sentence carried into the next chunk | Cheap continuity safeguard at a topic boundary; semantic grouping already minimizes context loss, so no large fixed overlap is needed |
| Top-K | 5 | Configurable; injected context size now varies with actual chunk length instead of a fixed 5×500 tokens |
| Relevance threshold | 0.5 (cosine distance) | Chunks above this are discarded before the LLM call |
| Tag match threshold | 0.3 (cosine distance) | Documents above this are excluded from the tag pre-filter |

### Chunking Strategy (context-aware + semantic)

1. **Structural split (hard boundaries)** — split the markdown on headers first. A chunk never spans two sections; this is what makes `[Source: filename]` citations meaningful instead of citing a fragment straddling two unrelated topics.
2. **Sentence split within each section** — split section text into sentences.
3. **Embed every sentence** (batched calls to `nomic-embed-text` — this is the extra cost vs. fixed chunking; it's a one-time ingestion cost, not a per-query cost).
4. **Compute breakpoints** — cosine distance between each pair of consecutive sentence embeddings. Distances at or above the section's own 95th-percentile distance mark a topic shift; group sentences between breakpoints into a candidate chunk.
5. **Enforce size guardrails** — merge candidate chunks below `MinChunkChars` into a neighbor; force-split (at the nearest sentence boundary) any candidate chunk above `MaxChunkChars`.
6. **Re-embed the final chunk text** for storage — sentence-level embeddings are only used to find boundaries; the stored `DocumentChunks.Embedding` is computed from the finished chunk, which is what's actually retrieved and shown to the LLM.

No LLM calls during chunking — only embedding calls, same model already used for retrieval.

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
  ├── postgres    pgvector/pgvector:pg16   (Postgres 16 + pgvector extension preinstalled)
  │     volume:   postgres_data → /var/lib/postgresql/data  (persistent)
  │     port:     5432:5432
  │     health:   pg_isready every 10s
  ├── migrator    DbUp console app — runs embedded SQL scripts (incl. CREATE EXTENSION vector), exits 0 on success
  │     depends:  postgres (waits for healthy)
  │     restart:  on-failure (retries if Postgres not yet accepting connections)
  ├── api         .NET 10, built from src/Backend/Document-Rag.Api/Dockerfile
  │     port:     5000:8080
  │     depends:  migrator (waits for service_completed_successfully)
  │     env:      ConnectionStrings, Ollama__BaseUrl=http://host.docker.internal:11434, Otel__OtlpEndpoint
  ├── alloy       grafana/alloy — OTLP receiver (4318) → forwards logs to Loki   (Phase 6)
  ├── loki        grafana/loki — log storage queried by Grafana                  (Phase 6)
  └── grafana     grafana/grafana — dashboards over Loki                         (Phase 6)
```

Ollama runs on the **host machine** — GPU passthrough into Docker containers is complex and unreliable. The API container reaches it via `host.docker.internal:11434`.

---

## Database Schema

All tables live in a dedicated **`rag`** schema (never Postgres's default `public`), use **singular** names, and share a common `BaseEntity` — `Id` (`BIGINT` identity, generated by Postgres), `CreatedAt`, and `UpdatedAt`. `Id` is assigned by the database (`GENERATED ALWAYS AS IDENTITY`), never by the app; the timestamps are stamped automatically by `AppDbContext` on save (`CreatedAt` on insert, `UpdatedAt` on insert + every update). Business code never sets any of the three. `Message.Role` is a native Postgres enum (`rag.message_role`), registered on the Npgsql data source. The naming/schema and `BaseEntity` columns are configured once in an EF base configuration inherited by every entity config — see Phase 1 (1.3.2–1.3.3).

### `rag.Document`
| Column | Type | Notes |
|---|---|---|
| Id | BIGINT | PK, identity — `GENERATED ALWAYS AS IDENTITY`, DB-assigned (from `BaseEntity`) |
| FileName | VARCHAR(500) | Original uploaded filename |
| StoredPath | VARCHAR(1000) | Path on local filesystem |
| ContentHash | VARCHAR(64) | SHA-256 hex — unique index, used for dedup |
| MarkdownContent | TEXT | Full converted markdown |
| Tags | jsonb | Native Postgres jsonb type — `List<string>` auto-generated tags e.g. `["quarterly revenue","Q3 2025"]` |
| TagsEmbedding | vector(768) | Centroid (average) of all tag embeddings — used for semantic document pre-filtering |
| CreatedAt | TIMESTAMPTZ | Upload timestamp (from `BaseEntity`) |
| UpdatedAt | TIMESTAMPTZ | Auto-maintained (from `BaseEntity`) |

### `rag.DocumentChunk`
| Column | Type | Notes |
|---|---|---|
| Id | BIGINT | PK, identity — `GENERATED ALWAYS AS IDENTITY`, DB-assigned (from `BaseEntity`) |
| DocumentId | BIGINT | FK → `rag.Document` **ON DELETE CASCADE** |
| ChunkIndex | INT | Order within document |
| Content | TEXT | Semantically-bounded chunk of the document (~300–2500 chars) |
| Embedding | vector(768) | Chunk embedding for similarity search — HNSW-indexed |
| CreatedAt | TIMESTAMPTZ | from `BaseEntity` |
| UpdatedAt | TIMESTAMPTZ | from `BaseEntity` |

### `rag.Session`
| Column | Type | Notes |
|---|---|---|
| Id | BIGINT | PK, identity — `GENERATED ALWAYS AS IDENTITY`, DB-assigned (from `BaseEntity`) |
| Title | VARCHAR(500) | Auto-generated from first message |
| AgentThreadState | jsonb | Serialized MAF `AgentThread` — conversation state MAF uses to reconstruct the thread on the next turn (see Phase 3) |
| CreatedAt | TIMESTAMPTZ | from `BaseEntity` |
| UpdatedAt | TIMESTAMPTZ | Auto-maintained (from `BaseEntity`) — bumped on each new message |

### `rag.Message`
| Column | Type | Notes |
|---|---|---|
| Id | BIGINT | PK, identity — `GENERATED ALWAYS AS IDENTITY`, DB-assigned (from `BaseEntity`) |
| SessionId | BIGINT | FK → `rag.Session` **ON DELETE CASCADE** |
| Role | rag.message_role | Native Postgres enum — `user` or `assistant` (C# `MessageRole`) |
| Content | TEXT | Message text |
| CreatedAt | TIMESTAMPTZ | from `BaseEntity` |
| UpdatedAt | TIMESTAMPTZ | from `BaseEntity` |

`rag.Message` remains the source of truth for the API/UI (session list previews, `GET /sessions/{id}/messages`); `AgentThreadState` is what MAF actually replays into the model each turn. They're kept in sync by the chat endpoint (Phase 3) — the same information exists in both, in different shapes for different purposes.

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
Chunk the markdown (semantic chunking)
    │  Split on headers (hard section boundaries) → split into sentences
    │  Embed every sentence → cut at topic-shift breakpoints (95th percentile distance)
    │  Enforce min/max chunk size guardrails; carry 1 trailing sentence as overlap
    │
    ▼
Re-embed each finished chunk in batches of 5
    │  IEmbeddingGenerator<string,Embedding<float>> → Ollama nomic-embed-text → Pgvector.Vector(768)
    │
    ▼
Bulk insert DocumentChunks with vector(768) embeddings
    │
    ▼
Generate tags via phi4-mini
    │  Input: first 2000 chars of markdown
    │  Output: JSON array of 5-10 descriptive tags
    │
    ▼
Embed each tag → average all embeddings → Pgvector.Vector(768) centroid
    │
    ▼
Update Document row: Tags (jsonb), TagsEmbedding (vector(768))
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
Embed question via IEmbeddingGenerator → Ollama nomic-embed-text → Pgvector.Vector(768)
    │
    ▼
Semantic tag pre-filtering
    │  CosineDistance on Documents.TagsEmbedding (pgvector <=> operator)
    │  Distance < 0.3 → collect matching Document IDs as filter set
    │  No match → filter set empty → search all documents
    │
    ▼
CosineDistance on DocumentChunks — TOP 5, ASC (HNSW-indexed)
    │  Filter set non-empty → WHERE DocumentId IN (filter set)
    │  Filter set empty     → no WHERE clause
    │
    ▼
Dynamic prompt builder
    │  Discard chunks with distance > 0.5 (relevance threshold)
    │  Zero chunks survive → save canned "no information" message, return immediately (no agent call)
    │  Build dynamic per-turn context:
    │    • confidence framing (avg distance: direct / relevant / loosely related)
    │    • single-doc vs multi-doc synthesis instruction
    │    • mandatory citation rule [Source: filename] (part of the agent's static instructions)
    │    • context block (chunks ordered most-relevant-first)
    │
    ▼
Restore the session's MAF AgentThread (from Sessions.AgentThreadState)
    │  Thread already carries prior turns — no manual history reconstruction/trim
    │
    ▼
agent.RunStreamingAsync(userMessage + context, thread)
    │  → ChatClientAgent wraps Ollama phi4-mini via IChatClient
    │  → yields IAsyncEnumerable<AgentRunResponseUpdate>
    │
    ▼
Stream each token as SSE event → frontend
    data: {"type":"token","content":"..."}
    │
    ▼
Save assembled assistant Message to DB
Persist the updated AgentThread back to Sessions.AgentThreadState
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

Both caches are invalidated (via a version token bump) on every document upload or delete. LLM responses are not cached — conversation history changes every turn. Conversation state itself is not a cache — it's the `Sessions.AgentThreadState` column (Phase 3), persisted, not evicted.

---

## API Surface

RESTful conventions throughout: paths name **resources** (nouns), never actions; the HTTP verb carries the intent (`GET` read, `POST` create, `PATCH` partial update, `DELETE` remove). Collections are plural (`/documents`, `/sessions`); a single resource is `/{collection}/{id}`; sub-resources nest under their parent (`/sessions/{id}/messages`). Responses use standard status codes — `200` OK, `201 Created` (with a `Location` header), `204 No Content` for deletes, `400`/`404`/`409` for client errors.

| Method | Path | Description |
|---|---|---|
| GET | /health | DB + Ollama connectivity check |
| POST | /documents | Upload and index a document (multipart) |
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
    │   │   │   ├── 01_Tables/
    │   │   │   │   ├── 0000_Extensions.sql
    │   │   │   │   └── 0001_InitialSchema.sql
    │   │   │   └── 02_Indexes/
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
| 1 | Backend foundation — .NET 10 minimal API, EF Core 10 + PostgreSQL/pgvector, Docker Compose, MAF wiring, health check |
| 2 | Document ingestion — upload, dedup, auto-replace, converters, semantic chunking, embeddings, tags, cascade delete |
| 3 | RAG query pipeline — tag-aware vector search, dynamic per-turn context, MAF agent + thread streaming, SSE |
| 4 | Conversation history — session CRUD, message persistence, auto-title |
| 5 | Frontend — React 19 + Vite + shadcn/ui (Tailwind v4), chat UI, session sidebar, document upload panel, light/dark theming |
| 6 | LogStreaming — OpenTelemetry logging → Loki/Grafana, live SSE `/logs` stream, frontend `/logs` page + nav, app-wide instrumentation |
| 7 | Caching — `IDistributedCache` over embeddings + search; version-token invalidation |
