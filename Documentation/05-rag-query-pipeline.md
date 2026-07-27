# RAG Query Pipeline

Scoped to how the retrieval + answer pipeline fits into the rest of the system: services
involved, control flow, HTTP contract, and the chunking/embedding mechanics behind it.

## Services involved

| Service | Role |
|---|---|
| `ChatService` | Orchestrates one full turn end-to-end (`StreamAnswerAsync`) |
| `VectorSearchService` | Two-stage retrieval: document-level tag pre-filter, then chunk-level search |
| `PromptBuilder` | Filters chunks by relevance threshold, renders context + confidence framing, holds the static system instructions |
| `SessionService` / `ISessionCache` | Persists messages, caches the session entity and its per-session message list (see [06-persistence-and-infra.md](06-persistence-and-infra.md#caching)) |

## Flow

```mermaid
sequenceDiagram
    participant U as Client (SSE)
    participant CS as ChatService
    participant EG as OllamaEmbeddingGenerator
    participant VS as VectorSearchService
    participant PG as Postgres + pgvector
    participant PB as PromptBuilder
    participant AI as AIAgent (Microsoft.Agents.AI) / Ollama phi4-mini

    U->>CS: POST /sessions/{id}/messages { content }
    CS->>PG: persist raw user message
    CS->>EG: embed(question)
    EG-->>CS: query vector (768-d)
    CS->>VS: SearchAsync(queryVector)
    VS->>PG: tag pre-filter (coarse, top 10 docs)
    VS->>PG: chunk search scoped to candidates (top K=5)
    VS-->>CS: ChunkSearchResult[]
    CS->>PB: BuildTurnContext(chunks)
    alt no chunk clears RelevanceThreshold
        PB-->>CS: null
        CS->>PG: persist canned "not found" assistant message + searchTokens
        CS-->>U: done event, noContext=true, searchTokens (no LLM call made)
    else at least one chunk survives
        PB-->>CS: rendered context + confidence framing
        CS->>CS: rebuild trimmed history from Messages table
        CS->>AI: RunStreamingAsync(history + question + context)
        AI-->>CS: streamed tokens
        CS-->>U: token events (SSE), forwarded live
        CS->>CS: group surviving chunks by source document → citations
        CS->>PG: persist full assembled answer + citations + token usage
        CS-->>U: done event with citations[], promptTokens, completionTokens, searchTokens
    end
```

## Chunking & embedding, briefly

Chunking (`ChunkingService`) is pure string processing, no embedding calls involved: split
markdown by header (`#`/`##`/`###`) so a chunk never straddles two sections, split each
section into sentences, greedily pack sentences up to `MaxChunkChars`, merge any
undersized trailing chunk into a neighbor, then prefix each chunk (except the first) with
the last sentence of the previous chunk as a cheap one-sentence overlap. See
[04-ingestion-pipeline.md](04-ingestion-pipeline.md) for where this runs in the write path.

Embeddings come from `nomic-embed-text` via Ollama (768 dimensions, matching the
`vector(768)` Postgres columns) at three call sites: per chunk at ingestion (batched x5),
per question at query time, and per document as a tag centroid (average of embedded tag
strings) used for the coarse pre-filter below.

Cosine **distance**, not similarity, is what's stored and thresholded throughout this
pipeline: it ranges 0 (identical) → 2 (opposite) and lower is better, so every threshold
below is a ceiling ("keep anything under X"), the opposite intuition from a similarity
score.

## Citations and token accounting

Once the streamed answer is complete, `ChatService` groups the chunks that survived the
relevance filter by `(DocumentId, FileName)` and turns each group into a citation —
`Relevance = 1 - min(Distance)` across that document's surviving chunks, sorted
descending. Citations are persisted alongside the assistant `Message`
(`MessageCitation` rows, `SetNull` if the source document is later deleted) and returned
in both the SSE `done` event and `GET /sessions/{id}/messages`. Token usage is tracked
across all three call sites: `SearchTokens` (embedding the question), `PromptTokens`/
`CompletionTokens` (the chat completion) — all nullable, since usage reporting depends on
what the underlying `IEmbeddingGenerator`/`IChatClient` implementation surfaces.

## Why this matters architecturally

- **The "no context" path never calls the LLM.** This is enforced in code
  (`PromptBuilder` returning `null` short-circuits `ChatService`), not just requested via
  the system prompt — the model is architecturally incapable of hallucinating an answer
  when retrieval comes up empty.
- **Conversation history lives only in the `Messages` table.** There is no persisted
  agent/thread object — every turn creates a fresh agent session and manually replays a
  character-budget-trimmed slice of prior messages. Retrieved chunks are appended only to
  the *current* turn's prompt and never written back into history, so stale context can't
  accumulate across turns.
- **Retrieval is global, not session-scoped.** A question in any conversation searches
  the entire document corpus; sessions only group the conversation transcript.

## RagOptions (query-time tuning knobs)

| Option | Default | Effect |
|---|---|---|
| `TopK` | 5 | Chunks returned by the fine-grained search |
| `TagMatchThreshold` | 0.3 | Cosine-distance ceiling for the coarse document pre-filter |
| `RelevanceThreshold` | 0.5 | Cosine-distance ceiling below which a chunk may be used in the answer |
| `MaxHistoryTokens` | 3500 | Rough (chars/4) budget for replayed conversation history |
| `ReservedAnswerTokens` | 1024 | Reserved output budget, pinned as `MaxOutputTokens` on the LLM call |
