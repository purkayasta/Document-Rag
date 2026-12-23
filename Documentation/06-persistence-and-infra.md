# Persistence & Infrastructure

## Database

Single PostgreSQL instance, schema `rag`, with the `pgvector` extension for similarity
search and built-in full-text search for keyword retrieval. See
[02-domain-model.md](02-domain-model.md) for the entity/table layout.

`AppDbContext` also registers a **native Postgres enum** `rag.message_role` (`user`,
`assistant`; mapped for Npgsql in `AppDbContext.ConfigureProvider`, alongside
`UseVector()`) rather than storing `MessageRole` as a string or int column — this makes
invalid values impossible at the database layer, not just the application layer.

## Migrations

The project uses standard **EF Core Migrations**
(`Document-Rag.Services/Infrastructure/Migrations/`):

- A single `InitialCreate` migration creates schema `rag`, the `message_role` enum, all 5
  tables (`Document`, `DocumentChunk`, `Session`, `Message`, `MessageCitation`), the HNSW
  vector index, the unique `ContentHash` index and all foreign keys. The two GIN full-text
  indexes are added with raw SQL in the same migration, built from the expressions in
  `FullTextSearch`.

Migrations run automatically at API startup (`DatabaseConfiguration.MigrateDatabaseAsync`,
gated by `appsettings.json`'s `MigrateDbOnStart: true`). An `AppDbContextFactory`
(`IDesignTimeDbContextFactory<AppDbContext>`) lets `dotnet ef` commands construct the
context without full DI (connection string taken from the first CLI argument), for
generating new migrations locally.

Schema changes are made by regenerating the single migration, not by stacking new ones:
there is no data migration, so after a schema change the local database is dropped and
recreated and documents are re-uploaded. A database created by an older migration set will
not upgrade in place — drop it (`docker compose down -v`) and let the API recreate it.

This replaced an earlier hand-rolled console app (`Document-Rag.Migrator`) that ran raw
`.sql` scripts in numbered folders. See
[07-design-decisions.md](07-design-decisions.md#migrations-ef-core-vs-hand-rolled-sql).

## docker-compose.yml

```yaml
services:
  postgres:
    image: pgvector/pgvector:pg19
    command: postgres -c hnsw.ef_search=200 -c hnsw.iterative_scan=relaxed_order
    environment: {POSTGRES_DB: document_rag, POSTGRES_USER: postgres, POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}}
    ports: ["127.0.0.1:5432:5432"]
    volumes: [postgres19_data:/var/lib/postgresql]
    healthcheck: pg_isready -U postgres  (interval 10s, retries 10, start_period 10s)
```

Only Postgres is containerized, from `pgvector/pgvector:pg19`: the pgvector project's image,
built on the official `postgres:19` (Debian) with pgvector added. `docker compose pull` picks up
newer pgvector and Postgres 19 minor releases. (The official Alpine image would be smaller, but
it has no pgvector package, so it would mean compiling pgvector in a Dockerfile of our own.)

Since Postgres 18 the official image keeps its data in `/var/lib/postgresql/<major>/docker`, so
the volume is mounted at `/var/lib/postgresql`. The volume is named per major version
(`postgres19_data`) because a new major can't open an older one's data directory — moving to the
next major means a fresh database or a dump and restore.

It listens on localhost only and has no default password:
Compose reads `POSTGRES_PASSWORD` from the git-ignored `.env`, and the API gets the connection
string with the password from .NET user secrets (see the README quick start). `appsettings.json`
holds no password.

The two `hnsw.*` settings matter: an HNSW scan otherwise
returns at most 40 rows (`hnsw.ef_search` default), which would silently cap the `TopK × 5`
hybrid candidates and scan mode's 2000-hit ceiling. Iterative scan is on by default since
pgvector 1.0; it is set explicitly so the mode doesn't depend on the installed version.

Ollama runs natively on the host at `http://localhost:11434` (not containerized — avoids
GPU passthrough complexity in Docker for a local dev setup). The compose file runs no API
container and no reverse proxy — it is dev-only infra, not a production deployment
definition. The API runs via `dotnet run`, the frontend via `npm start`; there is no API
Dockerfile.

## Model provider HTTP client

`OllamaAiProvider` builds its OllamaSharp clients on an `IHttpClientFactory` client with an
**infinite** `HttpClient` timeout, because OllamaSharp's own default (100 s) can cut off long
local generations. Calls that no user can cancel set their own limit through a linked
cancellation token instead: model listing 10 s, title generation 60 s, embedding 2 min per
ingestion batch, enrichment 5 min per call, scan verification 90 s per document. Chat answers
are bounded by the user cancelling the request. The chat, enrichment and embedding clients
are DI singletons, created once.

## Logging

- `LogBuffer` (singleton) — a fixed ring of the newest 1000 entries behind one `SemaphoreSlim(1, 1)`. Each
  entry gets the next sequence number, which is also its slot (`(sequence - 1) % 1000`), so
  new entries overwrite the oldest and `GetEntriesAfterAsync(n)` is a direct copy. Numbering and
  storing happen under the same semaphore, so readers always see entries in sequence order.
  `Append` waits synchronously (Serilog's `Emit` is synchronous); the stream reader waits with
  `WaitAsync`, so a disconnect cancels it.
- `LogBufferSink` (API project, `Logging/`) — a custom Serilog `ILogEventSink`, wired in via `.WriteTo.Sink(...)`
  in `LoggingConfiguration.AddSerilogLogging` alongside console and rolling-daily-file
  (`logs/log-.txt`) sinks, converts every log event into a `LogEntry` — rendered message,
  the message split into text and property-value segments, and every property's raw value —
  and appends it to `LogBuffer`. It lives in the API project because choosing and configuring
  Serilog happens there; `Document-Rag.Services` has no Serilog dependency and logs only
  through `ILogger<T>`. Session/chat log calls (in `ChatService`, `SessionService` and the
  chat SSE endpoint) use `{SessionId}` (and, in `SessionService`, `{SessionName}`)
  structured message templates; Serilog captures those as named properties on the event, and
  `LogBufferSink` lifts them onto `LogEntry.SessionId`/`SessionName` when present, so
  the Logs page can filter the stream down to a single conversation.
- Every entry carries a `Group` (`LogGroups`): **System** or **Application**, so the Logs page
  can split health checks and polling from what the app does for the user. A `LogGroup`
  property decides when present; `RequestLoggingMiddleware` sets it per request: System for
  endpoints marked `.AsSystemEndpoint()` (`GET /health`, `GET /documents/stats`,
  `GET /logs/stream`) and for requests with the `X-Poll: true` header (the Documents page's
  background status poll), Application for every other endpoint. Without the property, the
  app's own categories (`Document_Rag.*`) are Application and framework/library categories
  (ASP.NET Core, EF Core, Npgsql…) are System. Nothing is filtered out: the buffer, console and
  log file all get every event.
- Levels come from the `Serilog` section of `appsettings.json`: `Information` by default,
  with `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore.Database.Command` and
  `System.Net.Http.HttpClient` overridden to `Warning` to keep the stream readable.
- What gets logged: request method/path/status/duration (`RequestLoggingMiddleware`, logged under the
  matched endpoint as its category, e.g. `GET /documents/{id:long}`, so the Logs page shows and
  filters by endpoint; unmatched requests keep the middleware's own category),
  4xx rejections as warnings and 5xx as errors (`ExceptionHandlingMiddleware`), chat
  stages (history size, chunks kept, first-token latency, token usage, total time), retrieval
  counts (vector, keyword, fused, kept), scan matches, SSE client disconnects and stream
  failures, ingestion stages and timing, enrichment/verifier/title timeouts, and degraded
  health checks.
- Exposed via `GET /logs/stream` — SSE via `TypedResults.ServerSentEvents`. Each connection
  replays the whole buffer first (or starts after its `Last-Event-ID`/`?since=` resume point) and checks the
  buffer every 250 ms, so there are no per-connection queues or subscriptions; the buffer
  only has to cover a reconnect gap. `ServerSentEvents` only sends the response headers with
  the first event, so the stream opens with a named `ready` event (otherwise the client sits
  in "connecting" until something is logged) and sends a `heartbeat` event after 15 s without
  entries so proxies don't drop an idle connection. Both carry `data: null` and no id, so they
  don't move the resume point. See [03-api-reference.md](03-api-reference.md).

**Limitation:** this is a single-instance, in-memory log tailer. Each API instance has
its own buffer — it does not aggregate logs across multiple instances
the way Seq/ELK/Loki would. Acceptable for a single-user local app; would need to be
replaced by a shared log sink before running more than one instance.

## No session cache

Sessions and messages are read straight from Postgres on every request. Adding a message
writes the new message with its citations and the session's `UpdatedAt` in one save, and
never rewrites earlier messages. A citation whose document no longer exists is saved without
a `DocumentId`. See
[07-design-decisions.md](07-design-decisions.md#no-session-cache) for the trade-off.
