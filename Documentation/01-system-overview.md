# System Overview

Document-Rag is a local, single-user document RAG (retrieval-augmented generation) app:
upload documents, they get converted, chunked by structure, summarised and embedded, then a
chat interface answers questions grounded in those documents, citing sources — or says it
found nothing when no passage is relevant. Everything runs locally — Postgres+pgvector in
Docker for storage, vector search and keyword search, a local model provider (Ollama today)
on the host for embeddings, chat and document summaries, and an Angular single-page app talking to
the API over HTTP/SSE.

A message is answered in one of two modes: **search** (the normal chat path — the few most
relevant passages, hybrid vector + keyword retrieval) or **scan** ("how many…" / "list
every…" questions — every document considered, at most 30 read by the model, the answer built
in code). See [05-rag-query-pipeline.md](05-rag-query-pipeline.md).

## Full-stack layout

```mermaid
flowchart LR
    Browser["Browser<br/>Angular SPA (ng serve, :5173)"] -->|"/api/* → proxied"| API["Document-Rag.Api<br/>ASP.NET Core minimal API (:5240)"]
    API --> SVC["Document-Rag.Services<br/>domain + business logic"]
    SVC --> DB[(Postgres + pgvector)]
    SVC --> Ollama[Ollama<br/>embeddings + chat + enrichment]
```

The frontend (`src/Frontend/document-rag-web`) is a separate Angular project, not part
of the .NET solution — see [08-frontend.md](08-frontend.md). It calls the API through a
dev-server proxy (`/api/*` → `http://localhost:5240`, prefix stripped).

## Backend project layout

`src/Backend/Document-Rag.slnx` holds three .NET 11 projects — two production assemblies plus
a test project, no separate Domain/Infrastructure projects:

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
        Models[Models/*<br/>data-only records]
        Infra[Infrastructure/*<br/>entities, AppDbContext, EF configs, migrations]
        Features[Chat, Sessions, Documents,<br/>Retrieval, Scan, Health]
        Ai[Ai/*<br/>IAiProvider + OllamaAiProvider]
        Ing[Ingestion/*<br/>worker, converters, chunking, enrichment]
        Log[Logging/*<br/>LogBuffer: in-memory log ring]
        Opt[Options/*<br/>strongly-typed config]
    end
    subgraph TST["Document-Rag.Tests  (xUnit)"]
        Tests[Pure-logic unit tests]
    end
    API -->|references| SVC
    TST -->|references| SVC
```

`Document-Rag.Api` is deliberately thin — routing and DI wiring only, no business logic.
Everything that touches the database, a model, or the filesystem lives in
`Document-Rag.Services`, whose `ServiceCollectionExtensions.AddApplicationServices` is the
single DI entry point: options, `AppDbContext`, the chat client, a keyed enrichment
`IChatClient` and the embedding generator (all three built by `IAiProvider`), the singleton
`AIAgent`, and every service behind its interface. Non-entity classes are `sealed` by default.

NuGet versions are centralized (Central Package Management) in
`src/Backend/Directory.Packages.props`; the `.csproj` files reference packages without a
version. The model provider adapter uses [OllamaSharp](https://github.com/awaescher/OllamaSharp)
on top of `Microsoft.Extensions.AI`, and the chat agent is `Microsoft.Agents.AI`.

There used to be a fourth project, `Document-Rag.Migrator` (a console app that ran raw
`.sql` scripts). It has been removed and replaced by standard EF Core Migrations living
inside `Document-Rag.Services/Infrastructure/Migrations`. See
[07-design-decisions.md](07-design-decisions.md#migrations-ef-core-vs-hand-rolled-sql) for
why. Tests are described in [09-testing.md](09-testing.md).

## Request lifecycle

```mermaid
flowchart TD
    Req[HTTP request] --> Ex[ExceptionHandlingMiddleware]
    Ex --> RL[RequestLoggingMiddleware]
    RL --> Route{Endpoint}
    Route -->|/documents| DocEp[DocumentEndpoints]
    Route -->|/sessions| SessEp[SessionEndpoints]
    Route -->|/health| HealthEp[HealthEndpoints]
    Route -->|/logs| LogEp[LogEndpoints]
    LogEp --> LB[LogBuffer<br/>in-memory ring]
    DocEp --> DocSvc[Services layer]
    SessEp --> DocSvc
    HealthEp --> DocSvc
    DocSvc --> DB[(Postgres + pgvector)]
    DocSvc --> Ollama["Model provider (Ollama)<br/>embeddings + chat + enrichment"]
```

Startup order in `Program.cs`: configure Serilog (`AddSerilogLogging`) → register services
(`AddApiServices`: 15 MB Kestrel body limit, `AddApplicationServices`) →
build app → run EF migrations if `MigrateDbOnStart` is true (`MigrateDatabaseAsync`) →
wire middleware pipeline (`UseApiPipeline`) → map endpoints (`MapApiEndpoints`) → run.

`ExceptionHandlingMiddleware` maps `DuplicateDocumentException` → 409 and
`DocumentConversionException` → 422 (logged as warnings, no stack trace),
`HttpRequestException` (model provider unreachable, reported as "AI service is
unavailable.") → 503 and anything else → 500 (logged as errors);
`RequestLoggingMiddleware` logs method, path, status and elapsed ms for every request.

The API registers no CORS policy, so browsers block cross-origin pages from reading its
responses. The SPA does not need one: it reaches the API through the same-origin dev-server
proxy. Non-browser clients (curl, `Document-Rag.Api.http`) are unaffected. The API has no
authentication — it is meant to be reachable from the local machine only, and leaving CORS
off stops other websites open in the browser from reading documents, sessions or the log
stream.

## Runtime dependencies

| Dependency | Role | Where it runs |
|---|---|---|
| PostgreSQL 19 + pgvector | Relational data, vector similarity search and full-text search, one datastore | Docker (`docker-compose.yml`) |
| Model provider (Ollama today) | Embeddings (`qwen3-embedding:4b`, 1536-dim), chat (`qwen3.5:9b-mlx`) and enrichment (summaries/facts; `qwen3.5:4b-mlx` as shipped, the chat model when `Ai:EnrichmentModel` is empty). Context window `Ai:ContextWindowTokens` (8192) applied to every client; thinking is switched off for chat calls | Host machine, `localhost:11434` |
| Local disk | Uploaded file storage (`FileStorage:UploadPath`) | API host filesystem |
| Angular SPA | Chat/documents/logs/health UI | `ng serve` dev server (or a static build), `localhost:5173` |

The model provider is hidden behind `IAiProvider` (create a chat client, create an embedding
generator, list available models). `OllamaAiProvider` is the only class that knows it is
Ollama; `Ai:Provider` selects the adapter at startup and an unknown value fails fast with a
clear error.

`docker-compose.yml` only runs Postgres — the API self-migrates its schema on startup
(EF Core, see [06-persistence-and-infra.md](06-persistence-and-infra.md#migrations)) and
is run directly (`dotnet run`), not containerized end-to-end. No Redis, no external
vector DB, no message broker, no session cache — and the ingestion queue is an in-process `Channel<long>`. This is a
single-instance app; see [07-design-decisions.md](07-design-decisions.md) for the scaling
trade-off this implies.
