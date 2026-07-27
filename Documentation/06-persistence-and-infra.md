# Persistence & Infrastructure

## Database

Single PostgreSQL instance, schema `rag`, with the `pgvector` extension for similarity
search. See [02-domain-model.md](02-domain-model.md) for the entity/table layout.

`AppDbContext` also registers a **native Postgres enum** `rag.message_role` (`user`,
`assistant`) rather than storing `MessageRole` as a string or int column — this makes
invalid values impossible at the database layer, not just the application layer.

## Migrations

The project uses standard **EF Core Migrations**
(`Document-Rag.Services/Infrastructure/Migrations/`):

- `InitialCreate` — schema `rag`, the `message_role` enum, all 4 tables, all indexes
  (including both HNSW vector indexes) and foreign keys.
- `AddMessageTokenCounts` — adds nullable `PromptTokens`/`CompletionTokens` to `Message`.
- `AddMessageCitations` — adds the `MessageCitation` table (`MessageId` FK cascade,
  `DocumentId` FK `SetNull`, `FileName`, `Relevance`).
- `AddMessageSearchTokens` — adds nullable `SearchTokens` to `Message`.

Migrations run automatically at API startup (`DatabaseConfiguration.MigrateDatabaseAsync`,
gated by `appsettings.json`'s `MigrateDbOnStart: true`). An `AppDbContextFactory`
(`IDesignTimeDbContextFactory<AppDbContext>`) lets `dotnet ef` commands construct the
context without full DI, for generating new migrations locally.

This replaced an earlier hand-rolled console app (`Document-Rag.Migrator`) that ran raw
`.sql` scripts in numbered folders. See
[07-design-decisions.md](07-design-decisions.md#migrations-ef-core-vs-hand-rolled-sql).

## docker-compose.yml

```yaml
services:
  postgres:
    image: pgvector/pgvector:pg16
    environment: {POSTGRES_DB: document_rag, POSTGRES_USER: postgres, POSTGRES_PASSWORD: postgres}
    ports: ["5432:5432"]
    volumes: [postgres_data:/var/lib/postgresql/data]
    healthcheck: pg_isready -U postgres
```

Only Postgres is containerized. Ollama runs natively on the host at
`http://localhost:11434` (not containerized — avoids GPU passthrough complexity in
Docker for a local dev setup). There is no API container and no reverse proxy — this
compose file is dev-only infra, not a production deployment definition.

## Logging

- `LogBroadcaster` (singleton) — bounded ring buffer (last 1000 entries) plus a
  `ConcurrentDictionary<Guid, Channel<LogEntry>>` of live SSE subscribers (each channel
  bounded at 256, drop-oldest). Assigns each entry a monotonic sequence number.
- `BroadcastLogSink` — a custom Serilog `ILogEventSink`, wired in via `.WriteTo.Sink(...)`
  alongside console and rolling-daily-file sinks, converts every log event into a
  `LogEntry` and republishes it to `LogBroadcaster`. Session/chat log calls (in
  `ChatService`/`SessionService`) use `{SessionId}`/`{SessionName}` structured message
  templates; Serilog captures those as named properties on the event, and
  `BroadcastLogSink` lifts them onto `LogEntry.SessionId`/`SessionName` when present, so
  the Logs page can filter the stream down to a single conversation.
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
`Invalidate`. Every mutating `SessionService` operation (create, rename, delete, add
message) updates or invalidates both keys. This is a simple in-process cache — no Redis,
no distributed cache. See
[07-design-decisions.md](07-design-decisions.md#in-process-caching-vs-redis) for the
trade-off.
