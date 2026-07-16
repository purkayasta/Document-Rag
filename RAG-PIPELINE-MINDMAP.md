# Document-Rag — AI/RAG Pipeline Deep Dive (Interview Prep)

> Scope: the AI part only — chunking → embedding → storage → query embedding → vector
> search → LLM. Not backend/frontend plumbing. See `KT/rag-pipeline-deepdive.html` for the
> same content in a browsable form.

## 0. Mind map

```
Document-Rag AI Pipeline
│
├── A. Ingestion (write path)
│   ├── AcceptAsync (sync, HTTP request)
│   │   ├── SHA-256 hash → dedup check
│   │   ├── save raw file to disk
│   │   └── insert Document row, Status = Pending
│   ├── DocumentQueue (Channel<long>, unbounded, single reader)
│   └── DocumentProcessingWorker (BackgroundService)
│       └── ProcessAsync (async, off request thread)
│           ├── 1. Convert file → text
│           ├── 2. ChunkingService.Chunk(text)
│           ├── 3. Embed chunks (batched x5) → DocumentChunk.Embedding vector(768)
│           ├── 4. TagGenerationService → tags (jsonb) + centroid embedding
│           │        → Document.TagsEmbedding vector(768)
│           └── 5. Status = Completed / Failed
│
├── B. Chunking (ChunkingService — pure string processing, NO embedding calls)
│   ├── 1. Split on markdown headers (#, ##, ###) — section boundaries
│   ├── 2. Split each section into sentences (regex sentence boundary)
│   ├── 3. Greedy pack sentences into a chunk up to MaxChunkChars (2500)
│   ├── 4. Merge any chunk under MinChunkChars (300) into a neighbor
│   └── 5. Overlap: prefix each chunk (but the first) with the LAST
│            sentence of the previous chunk (not a % overlap)
│
├── C. Embedding generation
│   ├── Client: Microsoft.Extensions.AI + OllamaEmbeddingGenerator
│   ├── Model: nomic-embed-text  (→ 768 dimensions)
│   ├── Host: http://localhost:11434
│   └── 3 call sites:
│       ├── per chunk (ingestion, batch of 5)
│       ├── per question (query time, single vector)
│       └── per document (tags → centroid = average of tag vectors)
│
├── D. Vector storage — PostgreSQL + pgvector
│   ├── rag.DocumentChunk.Embedding    vector(768) NOT NULL
│   ├── rag.Document.TagsEmbedding     vector(768) NULLABLE
│   ├── rag.Document.Tags              jsonb (raw tag strings)
│   └── Indexes: HNSW, vector_cosine_ops on both columns
│         (chosen over IVFFlat — usable immediately, no training step)
│
├── E. Query-time retrieval (VectorSearchService, two-step)
│   ├── 1. Embed the question → Pgvector.Vector (768-d)
│   ├── 2. Tag pre-filter:
│   │      Documents.Where(TagsEmbedding != null)
│   │             .OrderBy(CosineDistance(queryVector))
│   │             .Where(distance <= TagMatchThreshold = 0.3)
│   │             .Take(10) → candidate doc ids
│   ├── 3. Chunk search, scoped to candidate docs (or global if none matched):
│   │      DocumentChunks.OrderBy(CosineDistance(queryVector))
│   │             .Take(TopK = 5)
│   └── CosineDistance() → pgvector's `<=>` operator, fully parameterized LINQ
│
└── F. LLM pass-down (ChatService + PromptBuilder + Microsoft Agent Framework)
    ├── PromptBuilder.BuildTurnContext(chunks)
    │   ├── drop chunks with distance > RelevanceThreshold (0.5)
    │   ├── if none survive → null → short-circuit, canned "not found" answer,
    │   │       NO LLM call at all
    │   ├── pick confidence framing: <=0.2 "answer directly", <=0.35 "relevant",
    │   │       else "loosely related, answer cautiously"
    │   └── render: "--- [filename] (relevance: X%) ---\n<chunk text>" per chunk
    ├── Static system instructions (baked into AIAgent once, at DI time):
    │       "Answer strictly from context. Say you don't know rather than
    │        fabricate. Cite every claim with [Source: filename]."
    ├── History: rebuilt from Messages table every turn (char-budget trimmed,
    │       ~4 chars/token estimate), RAG context appended ONLY to the
    │       current turn — never persisted into history
    ├── Fresh AgentSession per turn (agent.CreateSessionAsync())
    │       — NOT a persisted AgentThread; see "plan vs reality" below
    ├── ChatOptions: MaxOutputTokens = 1024, num_ctx = 8192 (pinned explicitly
    │       so Ollama doesn't silently truncate the oldest tokens first)
    └── agent.RunStreamingAsync() → tokens streamed to caller as they arrive
            (SSE), full text assembled + persisted at the end
```

---

## 1. Chunking — the text-splitting strategy

**File:** `ChunkingService.cs` — deliberately dumb, deterministic, no LLM/embedding calls.

Why it matters for the interview: a lot of RAG systems either (a) chunk by a naive fixed
character count (cuts mid-sentence, mid-table) or (b) chunk "semantically" using an LLM
call per boundary (expensive, slow, non-deterministic). This project takes a middle path:

1. **Structural split first** — split on markdown headers (`# `, `## `, `### `). A chunk
   never straddles two sections, so a chunk about "Installation" never blends into
   "Troubleshooting".
2. **Sentence split second** — each section is split into sentences using a regex sentence
   boundary (`(?<=[.!?])\s+|\n+`), so packing never cuts a sentence in half.
3. **Greedy packing** — sentences are appended to the current chunk until the next one
   would push it past `MaxChunkChars` (2500), then a new chunk starts. This bounds chunk
   size without needing a token counter.
4. **Undersized merge** — a trailing sliver chunk (e.g., a one-line section) below
   `MinChunkChars` (300) gets merged into a neighboring chunk instead of becoming a
   near-empty, useless embedding.
5. **1-sentence overlap** — instead of a percentage-based sliding window, each chunk is
   prefixed with the *last sentence* of the previous chunk. Cheap way to avoid losing
   context at a boundary without duplicating large spans of text.

**Config surface** (`RagOptions`): `MinChunkChars = 300`, `MaxChunkChars = 2500`. No
overlap % is configurable — it's fixed at "1 sentence" by the algorithm itself.

> Interview gotcha: there's a stray comment in `DocumentIngestionService.cs` claiming
> chunking "embeds every sentence internally to find topic breakpoints." That's stale/wrong
> — the real `ChunkingService` does zero embedding calls. Good example of "trust the code,
> not the comment" if asked to walk through it live.

---

## 2. Embedding generation

- **Library:** `Microsoft.Extensions.AI` abstraction (`IEmbeddingGenerator<string, Embedding<float>>`),
  backed by `OllamaEmbeddingGenerator` — keeps the embedding call provider-agnostic at the
  interface level even though only Ollama is wired up today.
- **Model:** `nomic-embed-text`, served locally by Ollama at `http://localhost:11434`.
  Produces **768-dimensional** vectors (matches the `vector(768)` Postgres columns —
  dimension is a hard contract between the model and the schema; swapping models means a
  migration).
- **Three distinct call sites**, all going through the same generator:
  1. **Chunk embeddings** at ingestion time — batched 5-at-a-time (`EmbeddingBatchSize = 5`)
     to balance throughput vs. memory/Ollama load.
  2. **Question embedding** at query time — a single `GenerateVectorAsync(question)` call
     per user turn.
  3. **Tag centroid embedding** — after tag generation, all generated tag strings for a
     document are embedded, then **averaged component-wise** into one centroid vector. This
     centroid is what powers the pre-filter step (see §4) — it's a cheap proxy for "what is
     this whole document broadly about," distinct from any single chunk's embedding.
- **Chat model is separate:** `phi4-mini`, used only for generation, not embedding —
  different model, different job.

---

## 3. Vector storage — PostgreSQL + pgvector

No external vector DB (no Qdrant/Pinecone/Weaviate) — vectors live directly next to the
relational data in Postgres, using the `pgvector` extension.

- `rag.DocumentChunk.Embedding` — `vector(768)`, `NOT NULL`. Every chunk always has an
  embedding (it's produced synchronously during ingestion before the row is considered
  complete).
- `rag.Document.TagsEmbedding` — `vector(768)`, nullable. Null until tag generation
  finishes; used purely as a pre-filter, not for final ranking.
- `rag.Document.Tags` — `jsonb`, the raw LLM-generated tag strings (human-readable,
  independent of the embedding).
- **Indexing:** `HNSW` (Hierarchical Navigable Small World) with `vector_cosine_ops` on both
  vector columns. Chosen over `IVFFlat` specifically because HNSW needs no training/build
  step and is usable immediately after insert — relevant for a system where documents are
  ingested continuously rather than bulk-loaded once.
- **Why colocate vectors with relational data instead of a dedicated vector DB:** one
  connection, one transaction boundary, one backup story, and joins between "give me the
  closest chunks" and "but only from documents tagged X" are just SQL — no cross-system
  fan-out. Trade-off: doesn't scale horizontally the way a purpose-built vector service
  would past a certain corpus size, but is the right call for a single-user local app.

---

## 4. Query-time flow — question → embedding → search

`VectorSearchService.SearchAsync` runs a **two-step search**, not a single flat kNN:

**Step 1 — Tag pre-filter (coarse, document-level):**
```csharp
Documents.Where(d => d.TagsEmbedding != null)
         .Select(d => new { d.Id, Distance = d.TagsEmbedding.CosineDistance(queryVector) })
         .Where(x => x.Distance <= TagMatchThreshold /* 0.3 */)
         .OrderBy(x => x.Distance)
         .Take(10)
         .Select(x => x.Id)
```
This narrows the corpus to the ~10 documents whose overall *topic* is closest to the
question, before ever touching individual chunks. If nothing matches, the search simply
falls through to a global chunk search — the pre-filter is an optimization/precision aid,
not a hard gate.

**Step 2 — Chunk search (fine-grained), scoped to the matched documents (or global):**
```csharp
query.Select(c => new ChunkSearchResult(c.Content, c.Document.FileName, c.ChunkIndex,
                                          c.Embedding.CosineDistance(queryVector)))
     .OrderBy(r => r.Distance)
     .Take(TopK /* 5 */)
```

Both steps use `Pgvector.EntityFrameworkCore`'s `.CosineDistance()` LINQ extension, which
translates directly to pgvector's `<=>` operator in the generated SQL — fully parameterized,
no string concatenation, no injection surface.

**Why two steps instead of one:** without the tag pre-filter, a chunk-only search across a
large library can surface a superficially similar chunk from an unrelated document (e.g., a
sentence that happens to share vocabulary). Filtering by document topic first, then
searching within that narrowed set, trades a small amount of recall for a meaningful
precision gain — the classic "coarse-then-fine" retrieval pattern (conceptually similar to
IVF's cluster-then-search, but implemented here as two independent pgvector queries rather
than one index type).

**Cosine distance, not similarity:** the code stores *distance* (`1 − cosine similarity`),
so it ranges 0 (identical) → 2 (opposite), and **lower is better** — every threshold in this
system is a ceiling ("keep anything below X"), which is the opposite intuition from a
similarity score where higher is better. Worth stating explicitly if asked to read the
thresholds live.

---

## 5. LLM pass-down — from chunks to a streamed answer

`ChatService.StreamAnswerAsync` owns one full RAG turn end-to-end:

1. **Load history** from the `Messages` table (source of truth — not from any framework-level
   thread object).
2. **Persist the raw question** immediately — the *unaugmented* text the user typed, never
   the RAG-decorated version. This matters: if you re-read history later, you see what the
   user actually asked, not question+context blended together.
3. **Embed the question → search → `PromptBuilder.BuildTurnContext(chunks)`.**
4. **No-context short-circuit:** if every retrieved chunk fails the `RelevanceThreshold`
   filter, `BuildTurnContext` returns `null`. The service skips the LLM call *entirely*,
   saves a canned "couldn't find relevant information" assistant message, and returns. This
   is a meaningful design choice — it guarantees the model is architecturally incapable of
   hallucinating an answer when retrieval comes up empty, rather than relying on the system
   prompt alone to refuse.
5. **History reconstruction + token budgeting:** prior messages are converted into
   `ChatMessage` objects and trimmed **newest-first** against a rough character budget
   (`MaxHistoryTokens × 4` chars — a `~4 chars/token` heuristic, explicitly marked as an
   estimate rather than a real tokenizer call). The RAG context for *this* turn is appended
   only to the current message, so retrieved chunks never leak into future turns' persisted
   history — each turn re-retrieves fresh context rather than accumulating stale context.
6. **Microsoft Agent Framework wiring:**
   - The `AIAgent` itself is built **once**, as a singleton, from the raw `OllamaChatClient`
     plus the static system instructions — so the system prompt is fixed at startup, not
     rebuilt per request.
   - Per turn, a **brand-new `AgentSession`** is created (`agent.CreateSessionAsync()`).
     There is no persisted `AgentThread`/session-state object saved to the database —
     conversation continuity is achieved entirely by manually replaying the trimmed message
     history into the fresh session each turn (step 5), not by the framework's own thread
     persistence. (See §6 for why — this was a deliberate fallback from the original design.)
   - `ChatClientAgentRunOptions` explicitly pins `MaxOutputTokens = 1024` and
     `num_ctx = 8192` — without pinning `num_ctx`, Ollama silently truncates the oldest
     tokens in the context window first, which would quietly drop the system prompt and
     retrieved chunks before it drops anything else. Pinning it makes truncation behavior
     predictable.
7. **Streaming:** `agent.RunStreamingAsync(...)` yields tokens as they're generated; each
   token is simultaneously appended to a buffer (for final persistence) and forwarded
   immediately to the caller (SSE) — so the UI shows tokens live instead of waiting for the
   full answer.
8. **Prompt construction** (`PromptBuilder`):
   - Static instructions (fixed, baked in): *"Answer strictly from the provided context. If
     the context doesn't contain the answer, say you don't know — never use outside
     knowledge or fabricate. Cite every claim with `[Source: filename]`."*
   - Dynamic per-turn context: chunks that survived the relevance filter are rendered as
     `--- [filename] (relevance: X%) ---` blocks, ordered by distance ascending (best match
     first), plus a confidence-framing instruction chosen from the *average* distance of the
     surviving chunks (tight match → "answer directly"; borderline → "answer cautiously").

---

## 6. Plan vs. reality (a genuinely good interview talking point)

The original design (`Plan/phase-3-rag-query.md`) sketched persisting a Microsoft Agent
Framework `AgentThread` per session (serialized into a `Sessions.AgentThreadState` jsonb
column), with a smoke test to validate whether that was viable. The actual code shows the
smoke test's fallback outcome was adopted instead: **no thread-state persistence exists at
all**; every turn creates a throwaway session and history is manually replayed from the
`Messages` table. This is a good example to bring up live — it shows the plan anticipated a
framework limitation, tested for it, and the codebase reflects the *result* of that test
rather than blindly following the original sketch. Other smaller deviations: `AsAIAgent(...)`
instead of the plan's `CreateAIAgent(...)` (renamed between MAF versions), and a condensed
3-sentence system prompt instead of the plan's 6 numbered rules.

---

## 7. System flow — Mermaid diagrams

### 7a. Ingestion (write path)

```mermaid
flowchart TD
    A[Client uploads file] --> B["AcceptAsync (sync)<br/>hash + dedup + save to disk"]
    B --> C[(Document row<br/>Status = Pending)]
    B --> D["DocumentQueue<br/>Channel&lt;long&gt;"]
    D --> E["DocumentProcessingWorker<br/>(background loop)"]
    E --> F["ProcessAsync"]
    F --> G["ChunkingService<br/>header split → sentence split →<br/>greedy pack → merge small → overlap"]
    G --> H["Embed each chunk<br/>(batched x5, nomic-embed-text)"]
    H --> I[(DocumentChunk<br/>Embedding vector(768))]
    F --> J["TagGenerationService<br/>LLM generates tags → embed tags → average = centroid"]
    J --> K[(Document.Tags jsonb<br/>Document.TagsEmbedding vector(768))]
    F --> L[(Document.Status = Completed / Failed)]
```

### 7b. Query (read path)

```mermaid
sequenceDiagram
    participant U as User
    participant CS as ChatService
    participant EG as OllamaEmbeddingGenerator
    participant VS as VectorSearchService
    participant PG as Postgres + pgvector
    participant PB as PromptBuilder
    participant AI as AIAgent (MAF) / Ollama phi4-mini

    U->>CS: question text
    CS->>EG: GenerateVectorAsync(question)
    EG-->>CS: query vector (768-d)
    CS->>VS: SearchAsync(queryVector)
    VS->>PG: tag pre-filter (CosineDistance <= 0.3, Take 10)
    PG-->>VS: candidate document ids
    VS->>PG: chunk search scoped to candidates (CosineDistance, Take 5)
    PG-->>VS: top-5 chunks + distances
    VS-->>CS: ChunkSearchResult[]
    CS->>PB: BuildTurnContext(chunks)
    alt no chunk passes RelevanceThreshold (0.5)
        PB-->>CS: null
        CS-->>U: canned "not found in documents" answer (no LLM call)
    else at least one chunk survives
        PB-->>CS: rendered context + confidence framing
        CS->>CS: rebuild trimmed history from Messages table
        CS->>AI: RunStreamingAsync(history + question+context, new AgentSession)
        AI-->>CS: streamed tokens
        CS-->>U: tokens forwarded live (SSE)
        CS->>PG: persist full assembled answer to Messages
    end
```
