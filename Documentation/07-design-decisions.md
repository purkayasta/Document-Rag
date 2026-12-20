# Design Decisions

Key architectural choices in this codebase, why they were made, and what they trade away.
Each section names the alternative that was passed over.

## Vectors colocated in Postgres vs. a dedicated vector DB

**Chosen:** pgvector extension inside the same Postgres instance as the relational data.
**Alternative considered:** a dedicated vector store (Qdrant, Pinecone, Weaviate).

| | Pros | Cons |
|---|---|---|
| pgvector (chosen) | One connection, one transaction boundary, one backup story. "Closest chunks, but only from documents tagged X" is one SQL query with a join — no cross-system fan-out or manual result-merging. Simpler ops for a single-user app. | Doesn't scale horizontally the way a purpose-built vector service would past a large corpus; HNSW build/query cost lives on the same DB instance as OLTP-style reads/writes. |
| Dedicated vector DB | Purpose-built ANN indexes, scales independently of relational load. | Two systems to run, back up, and keep consistent; every "search then join with relational metadata" becomes an app-level fan-out. Overkill for a local single-user tool. |

Right call here: the corpus size and concurrency this app targets don't justify a second
datastore.

## HNSW vs. IVFFlat

**Chosen:** HNSW (`vector_cosine_ops`) on both vector columns.

HNSW needs no training/build step and is queryable immediately after insert — relevant
because documents are ingested continuously (one at a time, as users upload), not
bulk-loaded once. IVFFlat requires a representative sample at index-build time to pick
good cluster centroids; with a cold or growing corpus, that either means rebuilding the
index periodically or accepting degraded recall until enough data exists. HNSW trades
higher index memory/build cost per insert for consistently good recall from the first row
onward — the right trade for this ingestion pattern.

## Two-stage retrieval (tag pre-filter + chunk search) vs. single flat kNN

**Chosen:** coarse document-level filter by tag-centroid distance (top 10 docs), then
fine-grained chunk search scoped to those documents.

A flat kNN over all chunks in a large library can surface a superficially similar chunk
from an unrelated document (shared vocabulary, different topic). Filtering by document
topic first trades a small amount of recall for a meaningful precision gain — conceptually
similar to IVF's cluster-then-search, but implemented as two independent pgvector queries
rather than one index type. The pre-filter is a soft aid, not a hard gate: if nothing
matches at the document level, the search falls through to a global chunk search rather
than returning nothing.

## No-context short-circuit as code, not prompt instruction

**Chosen:** `PromptBuilder` returns `null` when no chunk clears `RelevanceThreshold`,
and `ChatService` skips the LLM call entirely in that case.

An LLM instructed via system prompt to "say you don't know" can still be talked out of it
or drift under certain phrasings. Making "no relevant context → no LLM call" a code path
rather than a prompt request means the failure mode (hallucinating from outside knowledge)
is architecturally impossible when retrieval comes up empty, at the cost of a slightly
less "conversational" refusal (it's a canned message, not a generated one).

## Conversation history: message table replay vs. persisted agent thread

**Chosen:** every chat turn creates a fresh `AgentSession` and manually replays a
trimmed slice of the `Messages` table into it. No `AgentThread` state is persisted.

This was originally planned differently — persisting a Microsoft Agent Framework
`AgentThread` per session (serialized into a jsonb column) — but the smoke test for that
approach surfaced a framework limitation, and the fallback (manual replay from the
database) was adopted instead. Consequence: the `Messages` table is the single source of
truth for conversation state, with no separate framework-managed state to keep in sync or
migrate if the framework's serialization format changes. Cost: history has to be
reconstructed and token-budgeted on every turn instead of being restored cheaply.

## RAG context appended per-turn, never persisted into history

**Chosen:** retrieved chunks are added to the *current* prompt only; the persisted
`Message.Content` is always the raw, unaugmented user question.

Keeps the stored transcript meaningful on its own (what the user actually typed) and
guarantees each turn re-retrieves fresh context rather than accumulating increasingly
stale chunks from earlier turns as the conversation grows.

## Persist a chat turn only after it succeeds vs. saving the question up front

**Chosen:** `ChatService` writes the user question and the assistant answer together,
after the stream completes (or together with the canned reply on the no-context path).
**Alternative considered:** persist the question as soon as the request arrives (the
previous behaviour).

| | Pros | Cons |
|---|---|---|
| Persist after success (chosen) | A failed or cancelled reply leaves no orphaned question in the transcript, and a client retry doesn't store the question twice. History for the turn is a snapshot of the cached list taken before the turn, so the current question is never replayed to the model as history too. | A server crash mid-stream loses the question entirely (nothing to recover or show). The question's `CreatedAt` is the time of the save, not of the request. |
| Persist up front | Question survives any downstream failure; ordering timestamps reflect arrival. | Failures leave dangling questions without answers; retries duplicate them unless the client/server dedups. |

## Session title generation: separate endpoint vs. inside the chat stream

**Chosen:** `POST /sessions/{id}/title`, called by the UI after a reply while the session
still has its default title; `SessionService.GenerateTitleAsync` summarises the
conversation (4+ messages) with a plain `IChatClient` call.
**Alternative considered:** generate the title as a side step of the chat turn (the
previous behaviour).

| | Pros | Cons |
|---|---|---|
| Separate endpoint (chosen) | The chat stream only does RAG — no extra LLM call delaying the `done` event or failing the turn. Titles come from a real exchange (several messages, referenced document names) rather than the first question alone. Idempotent no-op once titled, so the client can call it freely. | One more round-trip and LLM call driven by the client; if the UI never calls it, the session keeps its default title. |
| Inside the stream | No extra endpoint; works for any client automatically. | Couples chat latency and failure modes to a cosmetic feature; ChatService takes on session-management concerns. |

## In-process caching vs. Redis

**Chosen:** `IMemoryCache`-backed `ISessionCache` (caches both the session entity and its
message list), no distributed cache.

For a single-instance, single-user local app, a distributed cache buys nothing but an
extra moving part (a Redis container, a connection to manage, cache-invalidation-across-
instances concerns that don't apply). If this app ever needs to run as more than one
instance, this — along with the in-process log broadcaster and the in-process ingestion
queue — is the first thing that would need to move to shared infrastructure.

## Ingestion: sync accept + async background processing vs. fully synchronous upload

**Chosen:** `AcceptAsync` does hash/dedup/save/insert-as-Pending synchronously and returns
immediately; conversion/chunking/embedding/tagging happens later via a background worker
reading from an in-process `Channel<long>`.

A fully synchronous upload (convert+chunk+embed inline before responding) would tie up
the request thread for however long the LLM/embedding calls take, and would make the
15MB upload endpoint's response time proportional to document size and Ollama load. The
async split makes upload latency near-constant and lets the worker recover in-flight work
after a crash (any `Pending`/`Processing` document is re-enqueued on startup). Trade-off:
the client must poll (`GET /documents` or `/documents/{id}`) to learn when a document
becomes searchable — there's no push notification for ingestion completion today.

## Migrations: EF Core vs. hand-rolled SQL

**Chosen:** standard EF Core Migrations, replacing an earlier custom console app
(`Document-Rag.Migrator`) that ran numbered `.sql` scripts.

The hand-rolled approach required maintaining a separate project, a bespoke runner, and
manually keeping SQL in sync with the C# entity configurations. EF Migrations generate
from the same `AppDbContext`/entity configuration code that the app already uses, so the
schema and the ORM mapping can't drift apart, at the cost of the generated SQL being less
hand-tunable than bespoke scripts would be (relevant mainly for the two HNSW index
definitions, which EF/`Pgvector.EntityFrameworkCore` handle via extension methods, not raw
SQL you'd write by hand).

## Chat and embedding models: Ollama-only, via `Microsoft.Extensions.AI` abstraction

**Chosen:** embeddings and chat both go through `Microsoft.Extensions.AI`'s
`IEmbeddingGenerator`/`IChatClient` interfaces, backed today only by
[OllamaSharp](https://github.com/awaescher/OllamaSharp), whose `OllamaApiClient` implements
both interfaces. (The earlier `Microsoft.Extensions.AI.Ollama` preview package is deprecated
by Microsoft in favour of OllamaSharp.) The adapter gives it an `IHttpClientFactory` client
with an infinite timeout, because OllamaSharp's default 100 s `HttpClient` timeout can cut
off long local generations; requests are bounded by cancellation tokens instead.

Using the abstraction (rather than calling an `OllamaClient` directly everywhere) keeps
provider swap-out plausible without touching call sites, even though no other provider is
wired up. Provider-specific model options (`MaxOutputTokens` from `ReservedAnswerTokens`,
Ollama's `num_ctx`) are configured once on the agent's chat-client pipeline in
`ServiceCollectionExtensions`, and `ChatService` depends only on `IVectorSearchService`,
`IPromptBuilder`, `ISessionService`, the embedding generator and the `AIAgent` — so
retrieval, prompt wording, storage and the LLM stay independently replaceable. The real hard constraint isn't the client abstraction, though — it's that the
embedding dimensionality (768, from `nomic-embed-text`) is baked into the `vector(768)`
Postgres columns. Swapping the embedding model later is a migration, not a config change.

## Frontend: in-house router and native inputs vs. routing/UI libraries

**Chosen:** a small History-API router built on `useSyncExternalStore` (`lib/router.ts`: `usePathname`, `navigate`;
`components/Link.tsx`; `lib/matchPath.ts` with a `node:test` check), a native
`<input type="file">` plus drag events for uploads, and the app's own `ThemeProvider`.
**Alternative considered:** `react-router`, `react-dropzone` and `next-themes` (all
previously installed).

| | Pros | Cons |
|---|---|---|
| In-house / native (chosen) | Entry chunk dropped from 522 kB to 432 kB. The app has a handful of flat routes, so a full router's loaders, nested layouts and data APIs went unused. Fewer dependencies to upgrade and audit. Fixed a real bug: `next-themes`' provider was never mounted, so toasts ignored the theme toggle; the toaster now reads the app's own provider. | No nested routes, route loaders, scroll restoration or blockers — anything beyond path matching has to be written by hand. Drag-and-drop edge cases (e.g. directory drops, MIME sniffing) that `react-dropzone` handles are not covered. |
| Libraries | Batteries included, well-documented, familiar to other developers. | Bundle weight and upgrade churn for features this app doesn't use. |
