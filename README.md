<h1 align="center">
  <img src="docs/assets/banner.svg" width="100%" alt="Document-Rag: ask your documents, get answers that cite their sources" />
</h1>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white" alt=".NET 11" />
  <img src="https://img.shields.io/badge/Angular-22-DD0031?logo=angular&logoColor=white" alt="Angular 22" />
  <img src="https://img.shields.io/badge/PostgreSQL-19%20%2B%20pgvector-4169E1?logo=postgresql&logoColor=white" alt="PostgreSQL + pgvector" />
  <img src="https://img.shields.io/badge/Ollama-local%20LLM-000000?logo=ollama&logoColor=white" alt="Ollama" />
  <img src="https://img.shields.io/badge/status-active%20development-yellow" alt="Status" />
</p>

<p align="center">
  A local, single-user document RAG app. Upload PDFs, Word docs, Markdown, or plain text;
  ask questions in a chat UI; get answers grounded in your documents, with sources cited —
  or an honest "I don't know" instead of a hallucinated one.
</p>

<p align="center">
  Everything runs locally: Postgres + pgvector for storage, vector search and keyword search,
  Ollama for embeddings, chat and document summaries. No cloud dependency, no API keys.
</p>

## Contents

- [Demo](#demo)
- [Features](#features)
- [Architecture](#architecture)
- [Tech stack](#tech-stack)
- [Quick start](#quick-start)
- [Project structure](#project-structure)
- [Documentation](#documentation)

## Demo

<p align="center">
  <img src="Documentation/assets/demo.gif" alt="Document-Rag demo: uploading a document and asking a grounded, cited question" width="800" />
</p>

<!-- Placeholder — record upload → ingestion → chat with citations, save as Documentation/assets/demo.gif -->

## Features

- **Drag-and-drop document upload** (`.pdf`, `.docx`, `.txt`, `.md`, 15MB cap) with
  content-hash dedup, replace-on-same-name, and live ingestion status
  (Pending → Processing → Completed/Failed, with retry for failures).
- **Structure-aware ingestion** — documents are chunked by their headings, lists and tables,
  summarised once, and every chunk is embedded together with its document's context.
- **Streaming chat**, grounded in your documents via hybrid vector + keyword search, with
  per-source citations and a relevance-aware "answer directly / cautiously / don't know"
  framing.
- **Scan mode** for "how many…" / "list every…" questions — every document is considered, at
  most 30 are read by the model, and the count, list and coverage are built in code.
- **Rich answers** — replies render as Markdown: bold/italic, lists, tables, and code
  blocks with syntax highlighting (light and dark themes).
- **Session management** — multiple conversations, auto-titled, renamed/deleted from a
  sidebar.
- **Live backend log stream and health dashboard** in the UI itself (DB, embedding,
  chat and enrichment model status).
- **Lean, fully local frontend** — pages and the Markdown renderer are lazy-loaded, the
  font is bundled, and there are no third-party network requests.

## Architecture

```mermaid
flowchart LR
    Browser["Angular SPA<br/>(chat, documents, logs, health)"] -->|HTTP + SSE| API["ASP.NET Core minimal API"]
    API --> SVC["Services layer<br/>ingestion · chunking · enrichment · hybrid search · scan · chat"]
    SVC --> DB[(Postgres + pgvector)]
    SVC --> Ollama["Ollama<br/>qwen3-embedding:4b (embed) · qwen3.5:9b-mlx (chat) · qwen3.5:4b-mlx (summaries)"]
```

Full design write-up, including the trade-offs behind each choice, lives in
[`Documentation/`](Documentation/README.md) — start there, or open
[`docs/index.html`](docs/index.html) for a single-page visual guide.

## Tech stack

| Layer | Stack |
|---|---|
| Backend | .NET 11, ASP.NET Core minimal APIs, EF Core, Npgsql, `Pgvector.EntityFrameworkCore`, `Microsoft.Extensions.AI` + `Microsoft.Agents.AI` + OllamaSharp, Serilog; NuGet versions in `Directory.Packages.props` |
| Frontend | Angular 22 (zoneless, signals, signal forms, `httpResource`), plain SCSS, no third-party runtime packages (in-house Markdown renderer, icons, toasts) |
| Data | PostgreSQL 19 + pgvector (`pgvector/pgvector:pg19`, HNSW cosine indexes) |
| LLM/Embeddings | Ollama, local — `qwen3-embedding:4b` (1536-dim), `qwen3.5:9b-mlx` (chat), `qwen3.5:4b-mlx` (document summaries and facts) |
| Tests / CI | xUnit v3, GitHub Actions |

## Quick start

**Prerequisites:** .NET 11 SDK, Node 22.22.3+, 24.15+ or 26+ (what Angular 22 requires), Docker, [Ollama](https://ollama.com) installed
and running.

```bash
# 1. Pull the models Ollama needs
ollama pull qwen3-embedding:4b
ollama pull qwen3.5:9b-mlx
ollama pull qwen3.5:4b-mlx

# 2. Choose a database password, give it to Docker and to the API, then start Postgres (with pgvector)
cp .env.example .env    # then set POSTGRES_PASSWORD in .env
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  "Host=127.0.0.1;Database=document_rag;Username=postgres;Password=<your password>" \
  --project src/Backend/Document-Rag.Api
docker compose up -d

# 3. Run the backend — applies EF Core migrations automatically on startup
cd src/Backend/Document-Rag.Api
dotnet run

# 4. Run the frontend, in a separate terminal
cd src/Frontend/document-rag-web
npm install
npm start
```

The `-mlx` models are built for Apple silicon; on other hardware, pull the builds without that suffix
and change the names in the settings files. `appsettings.Development.json` overrides
`appsettings.json` when the API runs in Development.

The schema is a single regenerated migration, so a database created by an earlier version does not
upgrade in place. `docker compose down -v` deletes it, **including all documents and chats**.

The database runs PostgreSQL 19 from the `pgvector/pgvector:pg19` image (the official `postgres:19`
image with pgvector added). Its data lives in the `postgres19_data`
volume. A new Postgres major version can't open an older one's data, so a database from before
the move to 19 (the `postgres_data` volume, PostgreSQL 16) is not picked up. Start fresh and
re-upload your documents, or dump the old database with the old image (`pg_dump`) and restore it
into the new one. `docker volume rm document-rag_postgres_data` removes the old volume once you
no longer need it.

Postgres applies `POSTGRES_PASSWORD` only when it creates the database. To change the password of an
existing one, keeping its data, start it and run
`docker compose exec postgres psql -U postgres -c "ALTER USER postgres PASSWORD '<your password>'"`.
User secrets are read only in Development; elsewhere set `ConnectionStrings__DefaultConnection`.

The frontend dev server (`http://localhost:5173`) proxies `/api/*` to the backend
(`http://localhost:5240`). Open `http://localhost:5173`, upload a document, and start
chatting.

Other frontend scripts: `npm run build` (type-check + production bundle), `npm run lint`
(oxlint), `npm test` (Node's built-in test runner). To build the backend, use
`src/Backend/CleanAndRebuild.sh` (macOS/Linux) or `CleanAndRebuild.ps1` (Windows) rather
than a bare `dotnet build`; run the backend tests with `dotnet test src/Backend/Document-Rag.Tests`.

Connection strings, Ollama host/model names, and RAG tuning knobs (chunk size, relevance
thresholds, etc.) live in `src/Backend/Document-Rag.Api/appsettings.json`.

## Project structure

```
src/
  Backend/
    Document-Rag.Api/         ASP.NET Core host — Program.cs, endpoints, DI wiring, DTOs, the Serilog sink behind the live log stream
    Document-Rag.Services/     Feature folders (chat, ingestion, retrieval, scan, ...), Models/, Infrastructure/ (entities, EF Core, migrations)
    Document-Rag.Tests/        xUnit tests for the pure logic (chunking, prompt building, log buffer)
    Directory.Packages.props   Central NuGet package versions for all three projects
  Frontend/
    document-rag-web/          Angular SPA — core/ (API clients, stores), chat/, documents/, logs/, health/, shell/, shared/
docker-compose.yml            Postgres + pgvector (only; API/frontend run locally, Ollama on host)
Documentation/                 Architecture docs (Markdown)
docs/                          Single-page HTML guide (served by GitHub Pages)
.github/workflows/             CI: build and test on pull requests and pushes to main
```

## Documentation

See [`Documentation/README.md`](Documentation/README.md) for the full breakdown:
system overview, domain model, API reference, ingestion pipeline, RAG query pipeline,
persistence/infra, design decisions (pros/cons per choice), the frontend, and testing. Or open
[`docs/index.html`](docs/index.html) for a single navigable page
covering all of it.
