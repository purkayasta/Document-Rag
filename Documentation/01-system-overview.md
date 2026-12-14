# System Overview

Document-Rag is a local, single-user document RAG (retrieval-augmented generation) app:
upload documents, they get chunked and embedded, then a chat interface answers questions
grounded in those documents, citing sources. Everything runs locally — Postgres+pgvector
in Docker, Ollama on the host for both embeddings and chat, and a React SPA talking to
the API over HTTP/SSE.

## Full-stack layout

```mermaid
flowchart LR
    Browser["Browser<br/>React SPA (Vite dev server, :5173)"] -->|"/api/* → proxied"| API["Document-Rag.Api<br/>ASP.NET Core minimal API (:5240)"]
    API --> SVC["Document-Rag.Services<br/>domain + business logic"]
    SVC --> DB[(Postgres + pgvector)]
    SVC --> Ollama[Ollama<br/>embeddings + chat]
```

The frontend (`src/Frontend/document-rag-ui`) is a separate Vite/React project, not part
of the .NET solution — see [08-frontend.md](08-frontend.md). It calls the API through a
dev-server proxy (`/api/*` → `http://localhost:5240`, prefix stripped).

## Backend project layout

Two .NET assemblies (`src/Backend/Document-Rag.slnx`), no separate Domain/Infrastructure
projects:

```mermaid
flowchart LR
    subgraph API["Document-Rag.Api  (ASP.NET Core minimal API host)"]
        Prog[Program.cs]
        Cfg[Configurations/*<br/>startup wiring]
        End[Endpoints/*<br/>route mapping]
        Mid[Middlewares/*]
        Dto[Dtos/*]
    end
    subgraph SVC["Document-Rag.Services  (class library)"]
        Models[Models/*<br/>entities]
        Infra[Infrastructure/*<br/>AppDbContext, EF configs, migrations]
        Services[Services/*<br/>ingestion, chunking, RAG, chat, session, title generation]
        BG[BackgroundServices/*<br/>DocumentProcessingWorker]
        Log[Logging/*<br/>Serilog broadcast sink]
        Opt[Options/*<br/>strongly-typed config]
    end
    API -->|references| SVC
```

`Document-Rag.Api` is deliberately thin — routing and DI wiring only, no business logic.
Everything that touches the database, an LLM, or the filesystem lives in
`Document-Rag.Services`, whose `ServiceCollectionExtensions.AddApplicationServices` is the
single DI entry point (options, `AppDbContext`, Ollama `IChatClient`/embedding generator,
the singleton `AIAgent`, and every service behind its interface). Non-entity classes are
`sealed` by default.

There used to be a third project, `Document-Rag.Migrator` (a console app that ran raw
`.sql` scripts). It has been removed and replaced by standard EF Core Migrations living
inside `Document-Rag.Services/Infrastructure/Migrations`. See
[07-design-decisions.md](07-design-decisions.md#migrations-ef-core-vs-hand-rolled-sql) for
why.

## Request lifecycle

```mermaid
flowchart TD
    Req[HTTP request] --> Ex[ExceptionHandlingMiddleware]
    Ex --> RL[RequestLoggingMiddleware]
    RL --> Cors[CORS]
    Cors --> Route{Endpoint}
    Route -->|/documents| DocEp[DocumentEndpoints]
    Route -->|/sessions| SessEp[SessionEndpoints]
    Route -->|/health| HealthEp[HealthEndpoints]
    Route -->|/logs| LogEp[LogEndpoints]
    LogEp --> LB[LogBroadcaster<br/>in-memory]
    DocEp --> DocSvc[Services layer]
    SessEp --> DocSvc
    HealthEp --> DocSvc
    DocSvc --> DB[(Postgres + pgvector)]
    DocSvc --> Ollama[Ollama<br/>embeddings + chat]
```

Startup order in `Program.cs`: configure Serilog (`AddSerilogLogging`) → register services
(`AddApiServices`: 15 MB Kestrel body limit, `AddApplicationServices`, allow-any CORS) →
build app → run EF migrations if `MigrateDbOnStart` is true (`MigrateDatabaseAsync`) →
wire middleware pipeline (`UseApiPipeline`) → map endpoints (`MapApiEndpoints`) → run.

`ExceptionHandlingMiddleware` maps `DuplicateDocumentException` → 409 and
`DocumentConversionException` → 422 (logged as warnings, no stack trace),
`HttpRequestException` (Ollama unreachable) → 503 and anything else → 500 (logged as
errors); `RequestLoggingMiddleware` logs method, path, status and elapsed ms for every
request.

## Runtime dependencies

| Dependency | Role | Where it runs |
|---|---|---|
| PostgreSQL 16 + pgvector | Relational data + vector similarity search, one datastore | Docker (`docker-compose.yml`) |
| Ollama | Embeddings (`nomic-embed-text`, 768-dim) + chat (`phi4-mini`, `num_ctx` 8192) | Host machine, `localhost:11434` |
| Local disk | Uploaded file storage (`FileStorageOptions.UploadPath`) | API host filesystem |
| React SPA | Chat/documents/logs/health UI | Vite dev server (or a static build), `localhost:5173` |

`docker-compose.yml` only runs Postgres — the API self-migrates its schema on startup
(EF Core, see [06-persistence-and-infra.md](06-persistence-and-infra.md#migrations)) and
is run directly (`dotnet run`), not containerized end-to-end. No Redis, no external
vector DB, no message broker — session/message caching is in-process `IMemoryCache`
(`ISessionCache`), and the ingestion queue is an in-process `Channel<long>`. This is a
single-instance app; see [07-design-decisions.md](07-design-decisions.md) for the scaling
trade-off this implies.
