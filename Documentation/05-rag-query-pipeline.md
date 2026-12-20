# RAG Query Pipeline

Scoped to how the retrieval + answer pipeline fits into the rest of the system: services
involved, control flow, HTTP contract, and the chunking/embedding mechanics behind it.

## Services involved

| Service | Role |
|---|---|
| `ChatService` (`IChatService`) | Orchestrates one full turn end-to-end (`StreamAnswerAsync`); knows nothing about pgvector, prompt wording, or provider options |
| `VectorSearchService` (`IVectorSearchService`) | Two-stage retrieval from a raw embedding (`SearchSimilarChunksAsync`): document-level tag pre-filter, then chunk-level search |
| `PromptBuilder` (`IPromptBuilder`, singleton) | `BuildTurnContext`: filters chunks by relevance threshold, renders context + confidence framing. `BuildConversation`: budget-trimmed history + context-grounded question. Holds `StaticInstructions` and `NoContextAnswer` |
| `TurnContext` | Rendered context text + surviving chunks; `ToCitations()` groups them into per-document citations |
| `AIAgent` (singleton) | `Microsoft.Agents.AI` agent over the Ollama `IChatClient`, built once in `ServiceCollectionExtensions` with the static instructions, `MaxOutputTokens` and Ollama `num_ctx` |
| `SessionService` / `ISessionCache` | Persists messages, caches the session entity and its per-session message list (see [06-persistence-and-infra.md](06-persistence-and-infra.md#caching)); also generates session titles |

## Flow

```mermaid
sequenceDiagram
    participant U as Client (SSE)
    participant CS as ChatService
    participant SS as SessionService
    participant EG as IEmbeddingGenerator (OllamaSharp)
    participant VS as VectorSearchService
    participant PG as Postgres + pgvector
    participant PB as PromptBuilder
    participant AI as AIAgent (Microsoft.Agents.AI) / Ollama phi4-mini

    U->>CS: POST /sessions/{id}/messages { content }
    CS->>SS: GetMessagesAsync (cached prior messages)
    CS->>EG: embed(question)
    EG-->>CS: query vector (768-d)
    CS->>VS: SearchSimilarChunksAsync(queryVector)
    VS->>PG: tag pre-filter (coarse, top 10 docs)
    VS->>PG: chunk search scoped to candidates (top K=10)
    VS-->>CS: ChunkSearchResult[]
    CS->>PB: BuildTurnContext(chunks)
    alt no chunk clears RelevanceThreshold
        PB-->>CS: null
        CS->>SS: persist user question + canned NoContextAnswer (with searchTokens)
        CS-->>U: done event, noContext=true, searchTokens (no LLM call made)
    else at least one chunk survives
        PB-->>CS: TurnContext (rendered context + chunks)
        CS->>PB: BuildConversation(prior messages, context, question)
        PB-->>CS: trimmed history + context-grounded question
        CS->>AI: RunStreamingAsync(messages) on a fresh AgentSession
        AI-->>CS: streamed tokens
        CS-->>U: token events (SSE), forwarded live
        CS->>CS: TurnContext.ToCitations()
        CS->>SS: persist user question, then answer + citations + token usage
        CS-->>U: done event with citations[], promptTokens, completionTokens, searchTokens
    end
```

The user's question is written to the database **only once the turn succeeds** (together
with the answer, or with the canned no-context reply). A failed or cancelled stream leaves
nothing behind — the endpoint emits an SSE `error` event (or just stops on disconnect),
and a retry from the client doesn't duplicate the question.

## Prompt construction

- **System instructions** (`PromptBuilder.StaticInstructions`, set once on the agent):
  answer strictly from the provided context, say "don't know" rather than use outside
  knowledge, don't mention file names/sources/relevance scores (the UI shows sources as
  badges), and format answers in Markdown (bold key terms, lists for steps, fenced code
  blocks with a language tag).
- **Turn context** (`BuildTurnContext`): chunks with `Distance <= RelevanceThreshold`
  survive (in retrieval order, closest first). A confidence line is picked from their
  average distance — `≤0.2` "directly answer", `≤0.35` "relevant", otherwise "may be
  loosely related. Answer cautiously." — followed by a synthesis line (multiple sources:
  "Synthesise information across these documents: …"; one source: "Answer based on: …")
  and each excerpt under a `--- [fileName] ---` header.
- **Conversation** (`BuildConversation`): prior messages are walked newest-first against a
  character budget of `MaxHistoryTokens × 4`; the first message that would overflow it
  stops the walk (older messages are dropped). The final user message is
  `{context}\n\nQuestion: {question}`.

## Chunking & embedding, briefly

Chunking (`ChunkingService`) is pure string processing, no embedding calls involved: split
markdown by header (`#`/`##`/`###`) so a chunk never straddles two sections, split each
section into sentences, greedily pack sentences up to `MaxChunkChars`, merge chunks under `MinChunkChars` into the
next one (a short tail folds into the previous), then prefix each chunk (except a
section's first) with the last sentence of the previous chunk as a cheap one-sentence
overlap. See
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

Once the streamed answer is complete, `TurnContext.ToCitations()` groups the chunks that
survived the relevance filter by `(DocumentId, FileName)` and turns each group into a citation —
`Relevance = 1 - min(Distance)` across that document's surviving chunks, sorted
descending. Citations are persisted alongside the assistant `Message`
(`MessageCitation` rows, `SetNull` if the source document is later deleted) and returned
in both the SSE `done` event and `GET /sessions/{id}/messages`. Token usage is tracked
across both query-time model calls: `SearchTokens` (embedding the question), `PromptTokens`/
`CompletionTokens` (the chat completion) — all nullable, since usage reporting depends on
what the underlying `IEmbeddingGenerator`/`IChatClient` implementation surfaces.

## Why this matters architecturally

- **The "no context" path never calls the LLM.** This is enforced in code
  (`PromptBuilder` returning `null` short-circuits `ChatService`), not just requested via
  the system prompt — the model is architecturally incapable of hallucinating an answer
  when retrieval comes up empty.
- **Conversation history lives only in the `Messages` table.** There is no persisted
  agent/thread object — every turn creates a fresh agent session and manually replays a
  character-budget-trimmed slice of prior messages (read through the in-process session
  cache). Retrieved chunks are appended only to the *current* turn's prompt and never
  written back into history, so stale context can't accumulate across turns.
- **Retrieval is global, not session-scoped.** A question in any conversation searches
  the entire document corpus; sessions only group the conversation transcript.

## Session title generation

Titles are generated **outside** the chat stream: after a reply completes, the UI calls
`POST /sessions/{id}/title` while the session still has its default title.
`SessionService.GenerateTitleAsync` is a no-op unless the title still starts with
`New Conversation` and the session has at least 4 messages. It sends the chat
`IChatClient` (not the RAG agent) a short transcript — referenced document names, then
each message truncated to 500 chars, capped at 3000 chars total — with instructions to
reply with a 3–6 word title. The first line of the reply is stripped of quotes/markdown
and trailing punctuation, capped at 100 chars, and saved via `RenameSessionAsync`; an
empty result leaves the title unchanged.

## RagOptions (query-time tuning knobs)

`Rag:` section in `appsettings.json` (values below are both the code defaults and the
shipped config).

| Option | Default | Effect |
|---|---|---|
| `TopK` | 10 | Chunks returned by the fine-grained search |
| `TagMatchThreshold` | 0.3 | Cosine-distance ceiling for the coarse document pre-filter |
| `RelevanceThreshold` | 0.5 | Cosine-distance ceiling at or below which a chunk may be used in the answer |
| `MaxHistoryTokens` | 3500 | Rough (chars/4) budget for replayed conversation history |
| `ReservedAnswerTokens` | 1024 | Output budget, applied as the default `MaxOutputTokens` on the agent's chat client at DI setup |

`MinChunkChars` (300) and `MaxChunkChars` (2500) live in the same class but only affect
ingestion. `Ollama:NumCtx` (default 8192) is passed to Ollama as `num_ctx` on every agent
call, alongside `Ollama:ChatModel` (`phi4-mini`) and `Ollama:EmbeddingModel`
(`nomic-embed-text`).
