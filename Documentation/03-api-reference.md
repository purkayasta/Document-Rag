# API Reference

All routes are minimal APIs, mapped by `Endpoints/*.cs` and registered in
`EndpointConfiguration.MapApiEndpoints()`.

## Documents (`DocumentEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| POST | `/documents` | Upload a file (`.pdf`, `.docx`, `.txt`, `.md`; 15MB cap). Hashes + stores it, inserts a `Pending` row, enqueues it for background processing. Returns **201**. |
| GET | `/documents?page=&pageSize=` | Paginated list of documents — summaries with chunk count, tags, status, `error`. `page` defaults to 1, `pageSize` to 20 (clamped 1–100). Returns a `PagedResponse<DocumentSummary>` (`items`, `page`, `pageSize`, `totalCount`, `totalPages`). |
| GET | `/documents/{id:long}` | Single document detail (includes `Error`, `ProcessedAt`) or **404**. |
| GET | `/documents/stats` | Ingestion metrics snapshot — rolling success/fail counts and failure ratio. |
| DELETE | `/documents/{id:long}` | Deletes the document row and its stored file. **204** / **404**. |
| POST | `/documents/{id:long}/retry` | Re-queues a `Failed` document for processing — resets it to `Pending`, clears `Error`, re-enqueues it. **404** if missing or not currently `Failed`. |

## Sessions & chat (`SessionEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| POST | `/sessions` | Create a new chat session. |
| GET | `/sessions?page=&pageSize=` | Paginated session summaries (title, timestamps, message count, last assistant preview), most recently updated first. Same `PagedResponse<T>` shape as `/documents`. |
| GET | `/sessions/{sessionId:long}` | Full session detail with all messages, or **404**. |
| PATCH | `/sessions/{sessionId:long}` | Rename a session (title 1–200 chars). |
| DELETE | `/sessions/{sessionId:long}` | Delete a session (cascades its messages). |
| GET | `/sessions/{sessionId:long}/messages` | List messages for a session (each includes `citations` and `searchTokens`), or **404**. |
| POST | `/sessions/{sessionId:long}/messages` | **The RAG chat endpoint.** Streams the answer via SSE. |

### The chat endpoint in detail

`POST /sessions/{sessionId}/messages` is the one non-trivial endpoint — it streams
Server-Sent Events rather than returning a single JSON body:

- Zero or more `{"type":"token","content":"..."}` events, one per streamed LLM token.
- A final event, either:
  - `{"type":"done","messageId":...,"promptTokens":...,"completionTokens":...,"searchTokens":...,"citations":[{"documentId":...,"fileName":...,"relevance":...}]}`
    — `citations` is one entry per distinct source document behind the answer, sorted by
    descending relevance.
  - `{"type":"done","noContext":true,"messageId":...,"searchTokens":...}` if no chunk
    cleared the relevance threshold (no LLM call was made in that case; `searchTokens`
    still reflects the question-embedding call).
- **404** if the session doesn't exist.
- The request is cancellable — every endpoint threads the request's `CancellationToken`
  down through the service layer, so a client disconnect (e.g. navigating away mid-stream)
  stops in-flight retrieval/generation instead of running it to completion unread.

See [05-rag-query-pipeline.md](05-rag-query-pipeline.md) for what happens between the
request arriving and the first token being emitted.

## Health (`HealthEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| GET | `/health` | Checks DB connectivity (`CanConnectAsync`) and Ollama model availability (`GET /api/tags`) for both the embedding and chat models. |

Response shape: `{ database: {ok, name}, embeddingModel: {ok, name}, chatModel: {ok, name} }` — consumed directly by the frontend's `HealthPage` (one card per check).

## Logs (`LogEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| GET | `/logs/stream` | SSE stream of `LogEntry` objects (each carries an optional `sessionId`/`sessionName` when the log line originated from a chat turn) — replays the last buffered entries (ring buffer, last 1000), then streams live until the client disconnects. |
| GET | `/logs?since=` | Polling alternative — returns entries newer than a sequence cursor, plus the current cursor, for clients that can't hold an SSE connection open. |

Both log endpoints read from a single in-process `LogBroadcaster` singleton — see
[06-persistence-and-infra.md](06-persistence-and-infra.md#logging) for the mechanism and
its single-instance limitation.
