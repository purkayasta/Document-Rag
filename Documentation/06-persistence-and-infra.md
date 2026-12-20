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
    image: pgvector/pgvector:pg16
    command: postgres -c hnsw.ef_search=200 -c hnsw.iterative_scan=relaxed_order
    environment: {POSTGRES_DB: document_rag, POSTGRES_USER: postgres, POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}}
    ports: ["127.0.0.1:5432:5432"]
    volumes: [postgres_data:/var/lib/postgresql/data]
    healthcheck: pg_isready -U postgres  (interval 10s, retries 10, start_period 10s)
```

Only Postgres is containerized. It listens on localhost only and has no default password:
Compose reads `POSTGRES_PASSWORD` from the git-ignored `.env`, and the API gets the connection
string with the password from .NET user secrets (see the README quick start). `appsettings.json`
holds no password.

The two `hnsw.*` settings matter: an HNSW scan otherwise
returns at most 40 rows (`hnsw.ef_search` default), which would silently cap the `TopK × 5`
hybrid candidates and scan mode's 2000-hit ceiling. Iterative scan needs pgvector ≥ 0.8, so
re-pull the image (`docker compose pull`) if it was fetched earlier.

Ollama runs natively on the host at `http://localhost:11434` (not containerized — avoids
GPU passthrough complexity in Docker for a local dev setup). The compose file runs no API
container and no reverse proxy — it is dev-only infra, not a production deployment
definition. The API runs via `dotnet run`, the frontend via `npm run dev`.

`src/Backend/Document-Rag.Api/Dockerfile` can build an API image (multi-stage,
`mcr.microsoft.com/dotnet/sdk:11.0-alpine` → `aspnet:11.0-alpine`) from the `src/Backend`
directory; it copies `Directory.Packages.props` before restoring, as Central Package
Management requires. Compose does not use it. `src/Backend/.dockerignore` keeps `bin/`,
`obj/`, `uploads/`, `logs/` and `artifacts/` out of the build context.

## Model provider HTTP client

`OllamaAiProvider` builds its OllamaSharp clients on an `IHttpClientFactory` client with an
**infinite** `HttpClient` timeout, because OllamaSharp's own default (100 s) can cut off long
local generations. Calls that no user can cancel set their own limit through a linked
cancellation token instead: model listing 10 s, title generation 60 s, embedding 2 min per
ingestion batch, enrichment 5 min per call, scan verification 90 s per document. Chat answers
are bounded by the user cancelling the request. The chat, enrichment and embedding clients
are DI singletons, created once.

## Logging

- `LogBroadcaster` (singleton) — bounded ring buffer (last 1000 entries) plus a
  `ConcurrentDictionary<Guid, Channel<LogEntry>>` of live SSE subscribers (each channel
  bounded at 256, drop-oldest). Assigns each entry a monotonic sequence number.
- `BroadcastLogSink` — a custom Serilog `ILogEventSink`, wired in via `.WriteTo.Sink(...)`
  in `LoggingConfiguration.AddSerilogLogging` alongside console and rolling-daily-file
  (`logs/log-.txt`) sinks, converts every log event into a `LogEntry` and republishes it
  to `LogBroadcaster`. Session/chat log calls (in `ChatService`, `SessionService` and the
  chat SSE endpoint) use `{SessionId}` (and, in `SessionService`, `{SessionName}`)
  structured message templates; Serilog captures those as named properties on the event, and
  `BroadcastLogSink` lifts them onto `LogEntry.SessionId`/`SessionName` when present, so
  the Logs page can filter the stream down to a single conversation.
- Levels come from the `Serilog` section of `appsettings.json`: `Information` by default,
  with `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore.Database.Command` and
  `System.Net.Http.HttpClient` overridden to `Warning` to keep the stream readable.
- What gets logged: request method/path/status/duration (`RequestLoggingMiddleware`),
  4xx rejections as warnings and 5xx as errors (`ExceptionHandlingMiddleware`), chat
  stages (history size, chunks kept, first-token latency, token usage, total time), retrieval
  counts (vector, keyword, fused, kept), scan matches, SSE client disconnects and stream
  failures, ingestion stages and timing, enrichment/verifier/title timeouts, and degraded
  health checks.
- Exposed via `GET /logs/stream` (SSE, replay-then-live) and `GET /logs?since=` (cursor
  polling) — see [03-api-reference.md](03-api-reference.md).

**Limitation:** this is a single-instance, in-memory log tailer. Each API instance has
its own buffer and subscriber set — it does not aggregate logs across multiple instances
the way Seq/ELK/Loki would. Acceptable for a single-user local app; would need to be
replaced by a shared log sink before running more than one instance.

## Caching

`ISessionCache` (`SessionCacheService`) wraps `IMemoryCache` and caches two things per
session: the `Session` entity itself (`session:{id}`) and its message list
(`messages:{id}`), via `GetOrLoadSessionAsync`/`GetOrLoadMessagesAsync`/`SetSession`/
`Invalidate`, with a 1-day expiry (sliding for loaded entries). Mutating `SessionService`
operations keep it in sync: create/rename (and title generation, which renames) overwrite
`session:{id}`; add-message appends to the cached message list and refreshes the session
entry; delete invalidates both keys. This is a simple in-process cache — no Redis,
no distributed cache. See
[07-design-decisions.md](07-design-decisions.md#in-process-caching-vs-redis) for the
trade-off.
