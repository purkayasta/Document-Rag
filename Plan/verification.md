# Verification

Acceptance checklists for every phase, consolidated. Work through a phase's list once its implementation is done; each item cites the sub-phase it validates.

---

## Verify Phase 1 Complete

- [x] **(1.1)** Three projects created: `Document-Rag.Services`, `Document-Rag.Api`, `Document-Rag.Migrator`
- [x] **(1.1)** `Document-Rag.Api` has project reference to `Document-Rag.Services`
- [x] **(1.1)** Migrator has no reference to Services or Api — standalone console app
- [x] **(1.2)** SQL scripts are `EmbeddedResource` in Migrator csproj
- [x] **(1.2)** Migrator (run locally or in container) creates the `rag` schema, the `vector` extension, and all 4 singular tables: `rag.Document`, `rag.DocumentChunk`, `rag.Session`, `rag.Message` — none in `public`
- [x] **(1.2)** `rag.DocumentChunk.Embedding` column is `vector(768)` type, HNSW-indexed
- [x] **(1.2)** `rag.Document.ContentHash` column has a unique index (`UX_Document_ContentHash`)
- [x] **(1.2)** Every table has `Id`, `CreatedAt`, `UpdatedAt` columns (the `BaseEntity` set); `Id` is `BIGINT GENERATED ALWAYS AS IDENTITY` — DB-assigned, never sent by the app
- [x] **(1.2)** `rag.message_role` enum type exists; `rag.Message.Role` uses it (not a string column)
- [x] **(1.4)** `NpgsqlDataSourceBuilder.MapEnum<MessageRole>("rag.message_role")` is registered so the driver round-trips the enum
- [x] **(1.2)** Both FK relationships have `ON DELETE CASCADE`
- [x] **(1.2)** `SchemaVersions` table exists with 3 entries (extensions+schema, tables, indexes); re-running is idempotent (exits 0, no re-apply)
- [x] **(1.3)** All entities derive from `BaseEntity`; `AppDbContext` stamps `CreatedAt` on insert and `UpdatedAt` on insert+update automatically (no manual timestamp assignment needed)
- [x] **(1.3)** `BaseEntityConfiguration<T>` receives the schema name and sets `ToTable(singularName, schema)`; every entity config inherits it
- [x] **(1.3)** `AppDbContext` lives in `Services` project, not API
- [x] **(1.4)** MAF's `AIAgent` resolves from DI, wrapping the same `IChatClient` used elsewhere — via `chatClient.AsAIAgent(...)` (MAF 1.13.0; the `CreateAIAgent` name in the phase-1 samples predates this release)
- [x] **(1.5)** API `Program.cs` has no migration logic — schema is the Migrator's responsibility
- [ ] **(1.5)** `GET /health` returns 200 with `database: "ok"`, both models showing `"ok"` — `database: "ok"` verified; model checks pending (Ollama runs on the host, not started during build verification)
- [x] **(1.6)** `docker-compose up` starts all three containers in order: postgres → migrator → api (host API port remapped `5001:8080` — macOS ControlCenter/AirPlay owns 5000)
- [x] **(1.6)** Projects are under `src/Backend/`, docker-compose.yml is at repo root (solution `Document-Rag.slnx` also under `src/Backend/`)

---

## Verify Phase 2 Complete

- [ ] **(2.5)** Upload a PDF → `Documents` row exists, N `DocumentChunks` rows with non-null `Embedding` values
- [ ] **(2.3)** Upload the **exact same PDF** again → 409 "already indexed", DB unchanged
- [ ] **(2.3)** Upload an **updated version** of the same filename (different content) → old document + all its chunks removed, new document indexed, only 1 row in `Documents` for that filename
- [ ] **(2.1)** Upload DOCX, TXT, MD → each indexes successfully
- [ ] **(2.5)** Upload `.exe` → 400 Bad Request
- [ ] **(2.5)** `GET /documents` returns all uploaded docs with correct chunk counts
- [ ] **(2.5)** `DELETE /documents/{id}` removes Document row, all its chunks (verify 0 orphan chunks in DB), and the file from disk
- [ ] **(2.5)** After delete, old conversation messages that referenced that document's content are still readable
- [ ] **(2.4)** Query via `psql`: `SELECT * FROM rag.DocumentChunk LIMIT 1;` — `Embedding` column contains vector data
- [ ] **(2.2)** Chunks respect header boundaries — a document with 2+ distinct sections produces chunks that don't straddle a header, and chunk size stays within `MinChunkChars`/`MaxChunkChars`

---

## Verify Phase 3 Complete

- [ ] **(3.1, first)** `.CosineDistance()` translates to valid SQL using pgvector's `<=>` operator with the query vector as a bound parameter — confirmed via `ToQueryString()`, and `EXPLAIN ANALYZE` shows the HNSW index is used, not a sequential scan
- [ ] **(3.1, first)** MAF `AgentThread` serialize/deserialize round-trips correctly, and it's confirmed whether per-call context is persisted into thread history or stays ephemeral — the outcome determines whether `Sessions.AgentThreadState` is used at all
- [ ] **(3.5)** `POST /sessions` creates a session with title "New Conversation"
- [ ] **(3.4)** `POST /sessions/{id}/messages` with a question about an uploaded document streams tokens (test with `curl --no-buffer`)
- [ ] **(3.4)** `SELECT * FROM rag.Message` shows both the user question and the fully assembled assistant answer
- [ ] **(3.4)** Ask a follow-up in the same session — the agent uses prior conversation turns as context
- [ ] **(3.3)** Ask something not in any document → response is "I don't have enough information..."
- [ ] **(3.4)** Session title auto-updates from "New Conversation" after first exchange (check with `GET /sessions/{id}`)
- [ ] **(3.4)** Streaming works — response appears incrementally, not all at once
- [ ] **(3.4)** A long conversation does not overflow the window — `num_ctx` is set per call and history is either MAF-managed or trimmed to `MaxHistoryTokens`; the system rules, chunks, and current question are always retained
- [ ] **(3.4)** Retrieved chunks from an old turn do not silently reappear/accumulate in a much later turn's context (guards against the risk called out in 3.1.3)

---

## Verify Phase 4 Complete

- [ ] **(4.1)** Create 3 sessions, send messages in each — `GET /sessions` returns all 3, ordered most recent first
- [ ] **(4.1)** `GET /sessions/{id}` returns the session with all messages ordered by `CreatedAt ASC`
- [ ] **(4.2)** `PATCH /sessions/{id}` updates the title — `GET /sessions` reflects the new title
- [ ] **(4.2)** `DELETE /sessions/{id}` removes the session — `SELECT * FROM rag.Message WHERE SessionId = '{id}'` returns 0 rows
- [ ] **(4.3)** Session title auto-generates from "New Conversation" after first exchange
- [ ] **(4.3)** Deleting a document does not affect any session's message history

---

## Verify Phase 5 Complete

- [ ] **(5.1)** `npx shadcn@latest init` completed — `components.json`, `src/lib/utils.ts` (`cn`), and theme tokens in `src/index.css` exist; `@/` alias resolves
- [ ] **(5.1)** App loads in browser at localhost:5173, styled with shadcn components (not unstyled HTML)
- [ ] **(5.1)** React Compiler active — `babel-plugin-react-compiler` in `vite.config.ts`; no manual `useMemo`/`useCallback`/`React.memo` in components
- [ ] **(5.1)** `ModeToggle` switches light/dark, the choice persists across refresh, and both modes render correctly
- [ ] **(5.1)** No hard-coded hex colors in components — only token classes (`bg-background`, `text-foreground`, `bg-primary`, …)
- [ ] **(all)** No manual CSS anywhere — only `src/index.css` (Tailwind import + shadcn tokens); no `.module.css`, styled-components, or inline color/size styles
- [ ] **(5.3)** Selecting a session navigates to `/chat/:sessionId`; refreshing that URL restores the conversation; browser back/forward works
- [ ] **(5.3)** Responsive: at `< md` the sidebar is a `Sheet` opened by a hamburger and the chat area is full-width; at `≥ md` the sidebar is a fixed column — no horizontal scroll or overflow at any width
- [ ] **(all)** Every component in `components/` takes props/callbacks only — no direct router or global-state access
- [ ] **(5.6)** Can upload a PDF — appears in document list
- [ ] **(5.4)** Can create a new chat session
- [ ] **(5.5)** Can type a question and see streamed response appear token-by-token
- [ ] **(5.4)** Can start a second session — both appear in sidebar
- [ ] **(5.4)** Can delete a session — it disappears from sidebar
- [ ] **(5.5)** Session titles auto-update from "New Conversation" after first exchange
- [ ] **(5.4)** Refreshing the page restores sessions (they're persisted in DB)
- [ ] **(5.5)** Streaming a response does not visibly re-render earlier message bubbles (confirm with React DevTools "highlight updates")

---

## Verify Phase 6 Complete

- [ ] **(6.1)** `ILogger<T>` resolves via DI in services/endpoints; entries appear on the console
- [ ] **(6.1)** No Serilog packages are referenced; `OpenTelemetry.Extensions.Hosting` + OTLP + Console exporters are
- [ ] **(6.3)** `curl --no-buffer http://localhost:5000/logs/stream` streams new entries live as they happen
- [ ] **(6.3)** `GET /logs?since=0` returns recent entries plus a numeric `cursor`
- [ ] **(6.4)** Uploading a document and asking a question produce informative logs across ingestion → search → chat
- [ ] **(6.4)** Tag/title generation failures log a `Warning` (the empty `catch` blocks are gone)
- [ ] **(6.5)** `docker-compose up` brings up `alloy`, `loki`, `grafana` alongside `postgres`/`migrator`/`api`
- [ ] **(6.5)** A log line emitted by the API appears in Grafana's Explore view (Loki data source) within a few seconds
- [ ] **(6.6)** `/logs` is reachable from the header nav menu; active route highlighted; responsive
- [ ] **(6.6)** Logs stream live into the page, color-coded by level, auto-scrolling; the level filter and clear work

---

## Verify Phase 7 Complete

- [ ] **(7.1)** `IMessageCache` resolves from DI (`AddMemoryCache()` + `MessageCache` registered in Phase 1)
- [ ] **(7.1)** `GET /sessions/{id}/messages` called twice — second call returns the same messages without a Postgres query (cache hit)
- [ ] **(7.1)** Sending a chat message persists both the user message and the streamed assistant reply to the DB and reflects immediately in the next `GET /sessions/{id}/messages` (no stale cache)
- [ ] **(7.1)** Deleting a session, then creating a new session with the same messages endpoint, shows no leftover messages from the deleted session (cache invalidated on delete)
