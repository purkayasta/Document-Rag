# Design Decisions

Key architectural choices in this codebase, why they were made, and what they trade away.
Each section names the alternative that was passed over.

## Vectors colocated in Postgres vs. a dedicated vector DB

**Chosen:** pgvector extension inside the same Postgres instance as the relational data.
**Alternative considered:** a dedicated vector store (Qdrant, Pinecone, Weaviate).

| | Pros | Cons |
|---|---|---|
| pgvector (chosen) | One connection, one transaction boundary, one backup story. Vector search, full-text search and the document join all live in one SQL dialect — no cross-system fan-out or manual result-merging, and one transaction when a replaced document's chunks are deleted. Simpler ops for a single-user app. | Doesn't scale horizontally the way a purpose-built vector service would past a large corpus; HNSW build/query cost lives on the same DB instance as OLTP-style reads/writes. |
| Dedicated vector DB | Purpose-built ANN indexes, scales independently of relational load. | Two systems to run, back up, and keep consistent; every "search then join with relational metadata" becomes an app-level fan-out. Overkill for a local single-user tool. |

Right call here: the corpus size and concurrency this app targets don't justify a second
datastore.

## HNSW vs. IVFFlat

**Chosen:** HNSW (`vector_cosine_ops`) on the chunk embedding column.

HNSW needs no training/build step and is queryable immediately after insert — relevant
because documents are ingested continuously (one at a time, as users upload), not
bulk-loaded once. IVFFlat requires a representative sample at index-build time to pick
good cluster centroids; with a cold or growing corpus, that either means rebuilding the
index periodically or accepting degraded recall until enough data exists. HNSW trades
higher index memory/build cost per insert for consistently good recall from the first row
onward — the right trade for this ingestion pattern. Because an HNSW scan returns at most
`hnsw.ef_search` rows, `docker-compose.yml` raises it and enables iterative scan (see
[06-persistence-and-infra.md](06-persistence-and-infra.md#docker-composeyml)).

## Hybrid retrieval vs. vector-only (and vs. a document-level gate)

**Chosen:** vector search + Postgres full-text search over chunks, fused with Reciprocal Rank
Fusion, capped per document, no hard document filter.
**Alternatives considered:** vector-only search, or gating chunks behind a document-level topic
filter (the earlier tag pre-filter).

| | Pros | Cons |
|---|---|---|
| Hybrid + RRF (chosen) | Exact words (names, ids, numbers) that embeddings blur are caught by keyword search; meaning-only matches are caught by vectors. RRF needs no score calibration between the two. Nothing is filtered out before it is scored, so a wrong document-level guess can no longer hide the right chunk. The per-document cap keeps one long document from filling the context. | Two queries per question, run sequentially because they share one scoped `DbContext`. Keyword hits have no vector distance, so confidence wording and citation relevance fall back to fixed values for them, and they bypass the distance threshold. `websearch_to_tsquery` ANDs every word, so long questions rarely get keyword hits. The `'english'` text-search configuration is fixed. |
| Vector-only / document gate | One query; simpler. | Misses exact-token matches; a gate that guesses the wrong document hides the right chunk entirely. |

## No-context short-circuit as code, not prompt instruction

**Chosen:** `PromptBuilder` returns `null` when no chunk clears the relevance floor,
and `ChatService` skips the LLM call entirely in that case.

An LLM instructed via system prompt to "say you don't know" can still be talked out of it
or drift under certain phrasings. Making "no relevant context → no LLM call" a code path
rather than a prompt request means the failure mode (hallucinating from outside knowledge)
is architecturally impossible when retrieval comes up empty, at the cost of a slightly
less "conversational" refusal (it's a canned message, not a generated one).

## Conversation history: message table replay vs. persisted agent thread

**Chosen:** every chat turn creates a fresh `AgentSession` and manually replays a
trimmed slice of the `Messages` table into it. No agent session state is persisted.

This was originally planned differently — persisting a Microsoft Agent Framework thread
(`AgentThread` in older releases, `AgentSession` today) per session, serialized into a jsonb
column — but the smoke test for that approach surfaced a framework limitation, and the
fallback (manual replay from the database) was adopted instead. Consequence: the `Messages`
table is the single source of truth for conversation state, with no separate
framework-managed state to keep in sync or migrate if the framework's serialization format
changes. Cost: history has to be reconstructed and token-budgeted on every turn instead of
being restored cheaply.

## RAG context appended per-turn, never persisted into history

**Chosen:** retrieved chunks are added to the *current* prompt only; the persisted
`Message.Content` is always the raw, unaugmented user question.

Keeps the stored transcript meaningful on its own (what the user actually typed) and
guarantees each turn re-retrieves fresh context rather than accumulating increasingly
stale chunks from earlier turns as the conversation grows.

## Persist a chat turn only after it succeeds vs. saving the question up front

**Chosen:** `ChatService` writes the user question and the assistant answer after the stream
completes (or together with the canned reply on the no-context path).
**Alternative considered:** persist the question as soon as the request arrives (the
previous behaviour).

| | Pros | Cons |
|---|---|---|
| Persist after success (chosen) | A failed or cancelled reply leaves no orphaned question in the transcript, and a client retry doesn't store the question twice. The model's history is built before the turn's messages are added, so the current question is never replayed to the model as history too. | A server crash mid-stream loses the question entirely (nothing to recover or show). The question's `CreatedAt` is the time of the save, not of the request. Question and answer are two saves, not one transaction, so a failure between them can still store the question alone. |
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

## No session cache

**Chosen:** read sessions and messages from Postgres each time.
**Alternative considered:** an `IMemoryCache` of each session and its message list (the
previous design).

For one user and a local database the cache saved very little, and it held a second copy of
the data that drifted from the database: a deleted document's id survived in cached
citations and broke the next save. The price is a few extra queries per message.

## Ingestion: sync accept + async background processing vs. fully synchronous upload

**Chosen:** `AcceptAsync` does hash/dedup/save/insert-as-Pending synchronously and returns
immediately; conversion, chunking, enrichment and embedding happen later via a background
worker reading from an in-process `Channel<long>`.

A fully synchronous upload (convert+chunk+enrich+embed inline before responding) would tie
up the request thread for however long the model calls take, and would make the 15MB upload
endpoint's response time proportional to document size and model load. The async split makes
upload latency near-constant and lets the worker recover in-flight work after a crash (any
`Pending`/`Processing` document is re-enqueued on startup). Trade-offs: the client must poll
(`GET /documents` or `/documents/{id}`) to learn when a document becomes searchable — there's
no push notification for ingestion completion today — and the single worker means one slow
document delays every later one, which is why each model call in ingestion has a time limit.

## Duplicates: reject identical content, silently replace the same name

**Chosen:** same hash is a 409; same file name with different content replaces the old
document once the new one has been processed into at least one chunk.

Re-uploading an edited file is the normal way to update a document, so it just works;
re-uploading the same bytes is an error rather than wasted work, and a unique index backs that
up against concurrent uploads. Deleting the old version only at the end means a new version
that fails to process costs nothing; the price is that both are listed until then. If the new
version fails (for example the model provider is down), it stays listed as `Failed` under the
same name while the old version keeps answering questions; delete the failed entry to clean up.
There is no re-index endpoint: delete and re-upload to rebuild.

## Structure-aware chunking vs. fixed-size or sentence chunking

**Chosen:** parse markdown into blocks, pack by section with a heading path; small documents
stay whole.

Headings, lists, tables and code fences are never cut mid-structure unless one block alone
exceeds the limit, and every chunk knows its section. The parser (`MarkdownBlockParser`) and
the packer (`ChunkPacker`) are separate pure classes, which is also what makes them
unit-testable. Cost: quality depends on the converters producing real headings — PDF heading
detection is a font-size heuristic, and a PDF with no clear size differences yields flat,
heading-less chunks.

## Document enrichment (summary + facts) vs. tags

**Chosen:** one best-effort model pass per document; its summary is prepended to every chunk
before embedding, and summary + facts are full-text searchable.
**Alternative considered:** LLM-generated tags with an embedded tag centroid used as a
document-level retrieval gate (the previous design).

A short tag list used as a retrieval gate can hide the right document when it guesses wrong.
A summary gives every chunk its document's context (a chunk saying "5 years" now knows whose
CV it is), and facts give scan mode a document-level text to match. Enrichment is generic (no
domain assumptions in the prompt), can use a separate, cheaper `Ai:EnrichmentModel`, and never
fails ingestion. Cost: one extra model call per document (more for long ones), and quality
depends on a small local model returning valid JSON.

## Scan mode with bounded model cost vs. one call per document

**Chosen:** exhaustive search without a model, one classifier call, at most 30 verifier calls,
result assembled in code.

Aggregate questions need every document considered, but 200 sequential model calls per
question would take far too long on a local model, and a model asked to count is unreliable.
Counting, sorting and the coverage numbers are code. Cost: the answer is explicit about its
limits — documents beyond the verification cap are reported as matched but not verified, and
a presence-only scan may include false positives. The user chooses the mode with a toggle;
the system does not guess.

## Migrations: EF Core vs. hand-rolled SQL

**Chosen:** standard EF Core Migrations, replacing an earlier custom console app
(`Document-Rag.Migrator`) that ran numbered `.sql` scripts.

The hand-rolled approach required maintaining a separate project, a bespoke runner, and
manually keeping SQL in sync with the C# entity configurations. EF Migrations generate
from the same `AppDbContext`/entity configuration code that the app already uses, so the
schema and the ORM mapping can't drift apart, at the cost of the generated SQL being less
hand-tunable than bespoke scripts would be. Two indexes EF cannot express — the GIN
full-text indexes over `to_tsvector` — are added with raw SQL inside the migration.

## Model provider behind one adapter (`IAiProvider`), Ollama as the only implementation

**Chosen:** `IAiProvider` creates the chat client and the embedding generator and lists
models; `OllamaAiProvider` is the only class that knows the provider; `Ai:Provider` selects it.
Embeddings and chat go through `Microsoft.Extensions.AI`'s `IEmbeddingGenerator`/`IChatClient`
interfaces.

Swapping provider means writing one adapter class and changing one config key. Today the
adapter uses [OllamaSharp](https://github.com/awaescher/OllamaSharp), whose `OllamaApiClient`
implements both interfaces (it replaced the `Microsoft.Extensions.AI.Ollama` preview package,
which Microsoft deprecated in favour of OllamaSharp). The provider-specific context-window
option (`num_ctx`) is applied inside the adapter to *every* client — chat, enrichment and
embedding. App code, config keys and error text say "AI", not "Ollama".

The adapter gives OllamaSharp an `IHttpClientFactory` client with an infinite timeout,
because OllamaSharp's default 100 s `HttpClient` timeout can cut off long local generations.
In exchange, every call without a user who can cancel it sets its own time limit (see
[06-persistence-and-infra.md](06-persistence-and-infra.md#model-provider-http-client)).

`ChatService` depends on `IRetrievalService`, `IDocumentScanService`, `IPromptBuilder`,
`ISessionService` and the `AIAgent`, so retrieval, prompt wording, storage and the LLM stay
independently replaceable. The real hard constraint isn't the client abstraction, though —
it's that the embedding dimensionality (1536, requested from `qwen3-embedding:4b` via `AiOptions.EmbeddingDimensions`) is baked into the
`vector(1536)` column. Swapping the embedding model means regenerating the schema and
re-uploading documents, not a config change.

## Tests cover pure logic only

**Chosen:** xUnit for chunking, prompt building and the log buffer; no in-memory database
fakes. The Angular frontend has no tests yet.

An in-memory EF provider cannot run `tsvector` or pgvector operators, so a test using it
would pass while proving nothing. Postgres-backed search has to be checked against the real
database. Cost: SQL queries, the ingestion service, scan orchestration and the chat service
have no automated tests today. See [09-testing.md](09-testing.md).

## Frontend: Angular built-ins and small in-house pieces vs. UI libraries

**Chosen:** Angular 22 (zoneless, signals, signal forms, `httpResource`) with plain SCSS, and
in-house code for what a library would usually provide: Markdown rendering
(`shared/markdown.ts`), icons, toasts, the confirm dialog (native `<dialog>`), the upload drop
zone (native `<input type="file">` plus drag events) and the theme switch.
**Alternative considered:** Angular Material or Tailwind for styling, and packages such as
`marked`/`ngx-markdown` with a syntax highlighter for replies. (The app replaced a React UI
built on Tailwind, shadcn/ui and `react-markdown`.)

| | Pros | Cons |
|---|---|---|
| Built-ins + in-house (chosen) | No runtime dependencies beyond Angular, RxJS and tslib, so nothing else to upgrade or audit. The Markdown renderer escapes every character before it builds any tag and allows only safe link schemes, so it is safe by construction (Angular's sanitizer runs on top). Signals and zoneless change detection keep state simple and updates cheap; every page is a lazy chunk. | Markdown covers what the model writes (headings, emphasis, code, lists, tables, quotes, links), not all of CommonMark; there is no syntax colouring in code blocks. Components a UI kit would supply (menus, tooltips, focus traps) have to be written and kept accessible by hand. |
| Libraries | Complete, well-tested Markdown and components; familiar to other developers. | Bundle weight, upgrade churn and, for HTML-producing Markdown packages, a sanitising step to get right. |

