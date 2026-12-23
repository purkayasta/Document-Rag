# API Reference

All routes are minimal APIs, mapped by `Endpoints/*.cs` and registered in
`EndpointConfiguration.MapApiEndpoints()`. Every endpoint is also exercised in
`src/Backend/Document-Rag.Api/Document-Rag.Api.http`.

## Error responses

`ExceptionHandlingMiddleware` maps unhandled exceptions to a JSON `{ "error": "..." }`
body: `DuplicateDocumentException` → **409**, `DocumentConversionException` → **422**,
`HttpRequestException` (model provider unreachable, "AI service is unavailable.") → **503**,
anything else → **500**. 4xx rejections are logged as warnings, 5xx as errors with the stack
trace. Validation failures raised directly by endpoints (e.g. bad file type) return **400**
with a plain string body.

## Documents (`DocumentEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| POST | `/documents` | Multipart upload (form field `file`; `.pdf`, `.docx`, `.txt`, `.md`; 15MB cap → **400** otherwise). Hashes + stores it, inserts a `Pending` row, enqueues it for background processing. Returns **201** `{ id, fileName, status }`; **409** if identical content is already indexed. Uploading a different file with an existing file name replaces the old document (the new one is saved first, then the old one and its file are deleted). |
| GET | `/documents?page=&pageSize=` | Paginated list of documents, newest first — summaries with chunk count, status, `error`. `page` defaults to 1, `pageSize` to 20 (clamped 1–100). Returns a `PagedResponse<DocumentSummary>` (`items`, `page`, `pageSize`, `totalCount`, `totalPages`). |
| GET | `/documents/{id:long}` | Single document detail (includes `error`, `processedAt`) or **404**. |
| GET | `/documents/stats` | Ingestion metrics snapshot — `{ total, succeeded, failed, recentFailureRatio }`. |
| DELETE | `/documents/{id:long}` | Deletes the document row and its stored file. **204** / **404**. |
| POST | `/documents/{id:long}/retry` | Re-queues a `Failed` document for processing — resets it to `Pending`, clears `Error`, re-enqueues it. **204**, or **404** if missing or not currently `Failed`. |

## Sessions & chat (`SessionEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| POST | `/sessions` | Create a new chat session. **201** `{ id, title, createdAt }`. |
| GET | `/sessions?page=&pageSize=` | Paginated session summaries (`id`, `title`, `createdAt`, `updatedAt`, `messageCount`, `lastMessage` — first 80 chars of the latest assistant reply), most recently updated first. Same `PagedResponse<T>` shape as `/documents`. |
| GET | `/sessions/{sessionId:long}` | Full session detail (`id`, `title`, `createdAt`, `updatedAt`, `messages`), or **404**. |
| PATCH | `/sessions/{sessionId:long}` | Rename a session — body `{ title }` (1–200 chars, else **400**). **200** `{ id, title, updatedAt }` / **404**. |
| POST | `/sessions/{sessionId:long}/title` | Generate a title from the conversation via the chat model (60 s limit; on timeout the title is left unchanged). Only acts while the session still has its default `New Conversation…` title and has 4+ messages; otherwise returns the session unchanged. **200** `{ id, title, updatedAt }` / **404**. The UI calls this after a reply completes. |
| DELETE | `/sessions/{sessionId:long}` | Delete a session (cascades its messages). **204** / **404**. |
| GET | `/sessions/{sessionId:long}/messages` | List messages for a session (`id`, `role`, `content`, `createdAt`, `promptTokens`, `completionTokens`, `citations`, `searchTokens`), or **404**. |
| POST | `/sessions/{sessionId:long}/messages` | **The RAG chat endpoint.** Body `{ content, mode? }` where `mode` is `"search"` (default) or `"scan"`; any other value is a **400**. Streams the answer via SSE (`TypedResults.ServerSentEvents`; 400/404 are decided before the stream starts, a mid-stream failure arrives as a final `{"type":"error"}` event). |

### The chat endpoint in detail

`POST /sessions/{sessionId}/messages` is the one non-trivial endpoint — it streams
Server-Sent Events (`data: {json}\n\n`, camelCase) rather than returning a single JSON body:

- Zero or more `{"type":"token","content":"..."}` events, one per streamed LLM token. In scan
  mode the code-built result arrives as a single `token` event.
- Scan mode only: `{"type":"progress","checked":N,"total":M}` events while documents are being
  verified (`total` is at most `Rag:VerifyMaxDocuments`). Never sent in search mode, and not
  sent at all for presence-only scans.
- A final event, either:
  - `{"type":"done","messageId":...,"promptTokens":...,"completionTokens":...,"searchTokens":...,"citations":[{"documentId":...,"fileName":...,"relevance":...}]}`
    — `citations` is one entry per distinct source document behind the answer, sorted by
    descending relevance.
  - `{"type":"done","messageId":...,"noContext":true,"searchTokens":...}` if no chunk
    cleared the relevance floor (no LLM call was made in that case; `searchTokens` still
    reflects the question-embedding call). No `token` event precedes it — the canned answer
    is persisted but not streamed, so the frontend fills the bubble itself (see
    [08-frontend.md](08-frontend.md)).
  - `{"type":"error","message":"Failed to generate a response. Please try again."}` if
    retrieval or generation throws mid-stream (the status code is already 200 by then).
- **404** (before any streaming) if the session doesn't exist.
- The request is cancellable — the document and session endpoints thread the request's
  `CancellationToken` down through the service layer, so a client disconnect (navigating
  away mid-stream, or the UI's Cancel button during a scan) stops in-flight retrieval,
  verification or generation instead of running it to completion unread; the disconnect is
  logged and the turn is not persisted.

The user question and the answer are saved only after the answer is complete, so a failed
or cancelled turn normally leaves nothing behind. They are written by two separate saves,
so a failure *between* them (rare) can leave the question stored without an answer.

See [05-rag-query-pipeline.md](05-rag-query-pipeline.md) for what happens between the
request arriving and the first token being emitted.

## Health (`HealthEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| GET | `/health` | Checks DB connectivity (`CanConnectAsync`) and model availability, asked of `IAiProvider` (for Ollama, `GET /api/tags` via OllamaSharp's `ListLocalModelsAsync`, capped at 10 s), for the embedding, chat and enrichment models. An unreachable or unresponsive model provider is reported as unavailable models (still **200**), not as an error. Logs a warning when any check is degraded. |

Response shape: `{ database: {ok, name}, embeddingModel: {ok, name}, chatModel: {ok, name}, enrichmentModel: {ok, name} }` — consumed directly by the frontend's `HealthPage` (one row per check).

## Logs (`LogEndpoints.cs`)

| Verb | Route | Description |
|---|---|---|
| GET | `/logs/stream` | SSE stream of `LogEntry` objects (each has a `group`, `"Application"` or `"System"`, and carries an optional `sessionId`/`sessionName` when the log line originated from a chat turn), A new connection first replays every entry still in the in-memory buffer (the newest 1000, oldest first), then streams new entries as they are logged. Returned with `TypedResults.ServerSentEvents`; each event's `id` is the entry's `sequence`, so a reconnecting `EventSource` (which sends `Last-Event-ID`) resumes exactly where it left off, and a client opening a fresh connection itself can pass `?since=<sequence>`. A resume point past the newest entry (the API restarted) resumes from the start of the new numbering. Entries arrive once and in order. The stream opens with a named `ready` event and sends a named `heartbeat` event after 15 s without entries; both have `data: null` and no `id` (so they don't move the resume point), and `EventSource.onmessage` ignores them. |

Each `LogEntry` is `{ sequence, timestamp, level, category, message, segments, properties,
exception, sessionId, sessionName }`:

- `level` is Serilog's level name (`Verbose`, `Debug`, `Information`, `Warning`, `Error`, `Fatal`);
  `category` is the logger's source (`SourceContext`).
- `message` is the rendered text. `segments` is the same message split into
  `{ text, property? }` pieces — literal text, or a property value as it appears in the message
  (format applied) with the property's name — so a UI can highlight values.
- `properties` holds every property of the event as raw text (`SessionId`, `StatusCode`,
  `ElapsedMs`, `RequestId`, …), everything except the category.
- `sessionId`/`sessionName` are lifted from those properties when present.

The stream reads from a single in-process `LogBuffer` singleton — see
[06-persistence-and-infra.md](06-persistence-and-infra.md#logging) for the mechanism and
its single-instance limitation.
