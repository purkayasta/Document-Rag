# RAG Query Pipeline

How a question turns into a grounded, streamed answer — services involved, control flow,
and the retrieval mechanics underneath. A message is sent in one of two modes: **search**
(the normal chat path) or **scan** (aggregate questions across all documents).

## Services involved

| Service | Role |
|---|---|
| `ChatService` (`IChatService`) | Orchestrates one full turn end-to-end (`StreamAnswerAsync`); picks search or scan from the request's `mode`; knows nothing about pgvector, prompt wording, or provider options |
| `QueryEmbedder` (`IQueryEmbedder`) | Embeds a question with `Ai:EmbeddingQueryPrefix`; shared by search and scan |
| `VectorSearchService` (`IVectorSearchService`) | Chunks closest to the query embedding by cosine distance (`SearchSimilarChunksAsync`). No filtering |
| `KeywordSearchService` (`IKeywordSearchService`) | Postgres full-text search with `websearch_to_tsquery` over chunk text + heading path (`SearchChunksAsync`) and over document file name + summary + facts (`SearchDocumentsAsync`) |
| `ReciprocalRankFusion` | Pure: merges ranked lists, score = Σ 1 / (60 + rank) |
| `ChunkSelection` | Pure: relevance floor, per-document cap, `TopK` |
| `RetrievalService` (`IRetrievalService`) | Search-mode orchestration: embed → vector search → keyword search → fuse → select |
| `PromptBuilder` (`IPromptBuilder`, singleton) | `BuildTurnContext`: renders the kept chunks into context with confidence framing (null when there are none). `BuildConversation`: budget-trimmed history + context-grounded question. Holds `StaticInstructions` and `NoContextAnswer` |
| `TurnContext` | Rendered context text + chunks; `ToCitations()` groups them into per-document citations |
| `AIAgent` (singleton) | `Microsoft.Agents.AI` agent over the provider's chat client, built once in `ServiceCollectionExtensions` with the static instructions and `MaxOutputTokens` |
| `DocumentScanService` (`IDocumentScanService`) | Scan-mode orchestration, with `ScanCandidateGrouper`, `ScanQuestionClassifier`, `ScanVerifier` and `ScanResultBuilder` |
| `SessionService` | Reads and persists sessions and messages; also generates session titles |

## Search mode

```mermaid
sequenceDiagram
    participant U as Client (SSE)
    participant CS as ChatService
    participant SS as SessionService
    participant RS as RetrievalService
    participant PG as Postgres (pgvector + full-text)
    participant PB as PromptBuilder
    participant AI as AIAgent (Microsoft.Agents.AI)

    U->>CS: POST /sessions/{id}/messages { content, mode: search }
    CS->>SS: GetMessagesAsync (prior messages)
    CS->>RS: RetrieveAsync(question)
    RS->>RS: embed question (query prefix)
    RS->>PG: vector search (TopK x 5 candidates)
    RS->>PG: keyword search (TopK x 5 candidates)
    RS->>RS: fuse with RRF, relevance floor, max 3 per document, TopK
    RS-->>CS: chunks + searchTokens
    CS->>PB: BuildTurnContext(chunks)
    alt no chunk survives
        PB-->>CS: null
        CS->>SS: persist user question + canned NoContextAnswer (with searchTokens)
        CS-->>U: done event, noContext=true (no LLM call made)
    else at least one chunk survives
        PB-->>CS: TurnContext (rendered context + chunks)
        CS->>PB: BuildConversation(prior messages, context, question)
        CS->>AI: RunStreamingAsync(messages) on a fresh AgentSession
        AI-->>CS: streamed tokens
        CS-->>U: token events (SSE), forwarded live
        CS->>SS: persist user question, then answer + citations + token usage
        CS-->>U: done event with citations[], token counts
    end
```

The user's question is written to the database **only once the turn succeeds** (together
with the answer, or with the canned no-context reply). A failed or cancelled stream leaves
nothing behind — the endpoint emits an SSE `error` event (or just stops on disconnect),
and a retry from the client doesn't duplicate the question.

An answer whose cited documents have all since been deleted or replaced stays in the
transcript, but `PromptBuilder` leaves it, and its question, out of the history sent to the
model. An answer that still cites at least one available document stays in the history.

### Hybrid retrieval

- **Two signals.** Vector search finds chunks that mean the same thing; keyword search finds
  chunks containing the question's words (names, codes, numbers that embeddings blur). Each
  returns `TopK × 5` ranked candidates. They run one after the other because they share one
  scoped `DbContext`.
- **Reciprocal Rank Fusion.** A chunk's score is the sum of `1 / (60 + rank)` over the lists
  it appears in, so a chunk found by both rises to the top and no score scales need
  reconciling. A chunk seen by both keeps its smaller vector distance and its keyword-hit flag.
- **Relevance floor.** A chunk is kept if its vector distance is ≤ `RelevanceThreshold` *or*
  keyword search found it. Nothing hard-filters documents out beforehand.
- **Per-document cap.** At most `MaxChunksPerDocument` (3) chunks per document, then the first
  `TopK` (8) overall — so one long document cannot crowd out all the others.
- Nothing left → the no-context short-circuit.

Cosine **distance**, not similarity, is what's stored and thresholded for vector hits: it
ranges 0 (identical) → 2 (opposite) and lower is better, so every threshold is a ceiling
("keep anything under X"). Keyword-only chunks have no distance, so they are never rejected
on distance and report a relevance of 0.5.

`websearch_to_tsquery` combines the question's words with AND (after dropping stop words), so
a long question only gets keyword hits from chunks that contain every remaining word; short,
specific questions benefit most from the keyword signal.

### Prompt construction

- **System instructions** (`PromptBuilder.StaticInstructions`, set once on the agent):
  answer strictly from the provided context, say "don't know" rather than use outside
  knowledge, don't mention file names/sources/relevance scores (the UI shows sources as
  badges), and format answers in Markdown (bold key terms, lists for steps, fenced code
  blocks with a language tag).
- **Turn context** (`BuildTurnContext`): a confidence line is picked from the average vector
  distance of the chunks that have one — `≤0.2` "directly answer", `≤0.35` "relevant",
  otherwise "may be loosely related. Answer cautiously." — or "match the question's keywords"
  when every chunk is keyword-only. Then a synthesis line (several sources: "Synthesise
  information across these documents: …"; one source: "Answer based on: …") and each excerpt
  under a `--- [fileName > heading path] ---` header, in rank order.
- **Conversation** (`BuildConversation`): prior messages are walked newest-first against a
  character budget of `MaxHistoryTokens × 4`; the first message that would overflow it
  stops the walk (older messages are dropped). The final user message is
  `{context}\n\nQuestion: {question}`.

### Citations and token accounting

Once the streamed answer is complete, `TurnContext.ToCitations()` groups the chunks by
`(DocumentId, FileName)` and turns each group into a citation — `Relevance = 1 - min(Distance)`
across that document's chunks (0.5 when only keyword hits), sorted descending. Citations are
persisted alongside the assistant `Message` (`MessageCitation` rows, `SetNull` if the source
document is later deleted) and returned in both the SSE `done` event and
`GET /sessions/{id}/messages`. Token usage is tracked across both query-time model calls:
`SearchTokens` (embedding the question), `PromptTokens`/`CompletionTokens` (the chat
completion) — all nullable, since usage reporting depends on what the provider surfaces.

## Scan mode — aggregate questions

"How many candidates know Java?" cannot be answered from the top 8 chunks, and one model
call per document would take far too long. Scan mode (a Search / Scan toggle in the chat
input) bounds the model cost. `DocumentScanService` runs four steps:

```mermaid
flowchart TD
    Q[Question, mode = scan] --> S1["1. Exhaustive search, no LLM<br/>vector + keyword chunk hits (ceiling 2000)<br/>+ document-level match on name, summary, facts"]
    S1 --> G["Relevance floor, group by document,<br/>best snippets per document"]
    G --> Z{Any matches?}
    Z -- no --> R0[Result: 0 documents matched]
    Z -- yes --> C["2. Classifier, one LLM call:<br/>needs reading, or presence only?"]
    C -- presence only --> RP["Result: list every search match<br/>(no per-document reading)"]
    C -- needs reading --> V["3. Verify up to VerifyMaxDocuments (30)<br/>one call each, sequential,<br/>progress events"]
    V --> RR["4. Result built in code:<br/>confirmed list + coverage counts"]
```

- **Search.** Vector and keyword chunk hits (up to 2000 each) are fused with RRF, filtered by
  the same relevance floor and grouped per document, keeping up to `MaxChunksPerDocument`
  snippets each. Documents that only matched at document level (file name, summary, facts)
  are added with their summary and facts as the snippet.
- **Classifier** (`ScanQuestionClassifier`). Decides whether the question needs reading
  (numbers, comparisons, negation, seniority) or only presence. A failure or unparseable reply
  counts as presence-only — the cheap path.
- **Verifier** (`ScanVerifier`). Per candidate, with that document's best excerpts:
  `{ matches, evidence, value }`, 90 s timeout each. A call that fails or returns invalid JSON
  marks the document *could not be evaluated*. Progress (checked of total) streams to the UI,
  and cancelling stops the loop.
- **Result built by code** (`ScanResultBuilder`). Writes the markdown: confirmed count and list
  with evidence (sorted by value, highest first, only when every value is numeric), then a
  **Coverage** block — documents matched by the search, verified by reading, matched but not
  verified (beyond the cap) and could not be evaluated. Counting and sorting never go through
  a model, and no final LLM summary is written. Confirmed documents (or, for presence-only
  scans, every match) become the message's citations.
- **Honest limits.** Counts cover only documents the search matched, and the answer says so; a
  presence-only scan lists search hits that may include false positives.

## Why this matters architecturally

- **The "no context" path never calls the LLM.** This is enforced in code
  (`PromptBuilder` returning `null` short-circuits `ChatService`), not just requested via
  the system prompt — the model is architecturally incapable of hallucinating an answer
  when retrieval comes up empty.
- **Conversation history lives only in the `Messages` table.** There is no persisted
  agent/thread object — every turn creates a fresh agent session and manually replays a
  character-budget-trimmed slice of prior messages. Retrieved chunks are appended only to the *current* turn's prompt and never
  written back into history, so stale context can't accumulate across turns.
- **Retrieval is global, not session-scoped.** A question in any conversation searches
  the entire document corpus; sessions only group the conversation transcript.
- **Each retrieval concern sits behind its own interface** — embedding, vector search, keyword
  search, fusion, prompt building, scan, and the chat model — so each can be replaced
  independently.

## Session title generation

Titles are generated **outside** the chat stream: after a reply completes, the UI calls
`POST /sessions/{id}/title` while the session still has its default title.
`SessionService.GenerateTitleAsync` is a no-op unless the title still starts with
`New Conversation` and the session has at least 4 messages. It sends the chat
`IChatClient` (not the RAG agent) a short transcript — referenced document names, then
each message truncated to 500 chars, capped at 3000 chars total — with instructions to
reply with a 3–6 word title. The call has a 60 s limit. The first line of the reply is
stripped of quotes/markdown and trailing punctuation, capped at 100 chars, and saved via
`RenameSessionAsync`; an empty result or a timeout leaves the title unchanged.

## Configuration — `Rag:` and `Ai:`

Values below are those in the shipped `appsettings.json`; where the code default (`RagOptions`,
`AiOptions`) differs, it is noted. `appsettings.Development.json` overrides them when the API runs
in Development. Thinking is switched off for every chat call (`OllamaAiProvider`).

| Key | Default | Effect |
|---|---|---|
| `Rag:TopK` | 8 (code default: 10) | Chunks passed to the model (candidates per search are `TopK × 5`) |
| `Rag:RelevanceThreshold` | 0.5 | Cosine-distance ceiling for a vector hit to count as relevant (keyword hits always pass) |
| `Rag:MaxChunksPerDocument` | 3 | Cap per document in search results, and snippets per document in scan |
| `Rag:MinChunkChars` / `MaxChunkChars` | 300 / 2500 | Chunk size bounds (ingestion) |
| `Rag:VerifyMaxDocuments` | 30 | Most documents a scan reads one by one |
| `Rag:MaxHistoryTokens` | 1500 (code default: 3500) | Rough (chars/4) budget for replayed conversation history |
| `Rag:ReservedAnswerTokens` | 1024 | Default `MaxOutputTokens` on the agent's chat client |
| `Ai:Provider` | `ollama` | Selects the `IAiProvider` adapter; an unknown value fails at startup |
| `Ai:BaseUrl` | `http://localhost:11434` | Provider endpoint |
| `Ai:ChatModel` / `EmbeddingModel` | `qwen3.5:9b-mlx` / `qwen3-embedding:4b` | Chat and embedding models (the embedding model fixes the 1536-dim column) |
| `Ai:EnrichmentModel` | `qwen3.5:4b-mlx` (code default: empty) | Model for summaries and facts; the chat model when empty |
| `Ai:ContextWindowTokens` | 8192 | Context window (Ollama `num_ctx`) applied to chat, enrichment and embedding clients |
| `Ai:EmbeddingDocumentPrefix` / `EmbeddingQueryPrefix` | empty / `Instruct: Given a web search query, retrieve relevant passages that answer the query\nQuery:` | Task prefixes for the Qwen3 embedding model, which instructs queries only (code default: both empty); leave empty for a model that uses none |

Hard-coded constants, not settings: RRF constant 60, candidates per search `TopK × 5`,
enrichment window 8000 chars × 10, facts cap 20, scan hit ceiling 2000. Time limits: scan
verifier 90 s per document, enrichment 5 min per call, embedding 2 min per ingestion batch,
title generation 60 s, model listing (health) 10 s. Chat answers and the scan classifier have
no time limit of their own — the user stops them by cancelling the request.
