# Document-Rag

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white" alt=".NET 10" />
  <img src="https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=black" alt="React 19" />
  <img src="https://img.shields.io/badge/PostgreSQL-16%20%2B%20pgvector-4169E1?logo=postgresql&logoColor=white" alt="PostgreSQL + pgvector" />
  <img src="https://img.shields.io/badge/Ollama-local%20LLM-000000?logo=ollama&logoColor=white" alt="Ollama" />
  <img src="https://img.shields.io/badge/status-active%20development-yellow" alt="Status" />
</p>

<p align="center">
  A local, single-user document RAG app. Upload PDFs, Word docs, Markdown, or plain text;
  ask questions in a chat UI; get answers grounded in your documents, with sources cited —
  or an honest "I don't know" instead of a hallucinated one.
</p>

<p align="center">
  Everything runs locally: Postgres + pgvector for storage and vector search, Ollama for
  embeddings and chat. No cloud dependency, no API keys.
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
  content-hash dedup and live ingestion status (Pending → Processing → Completed/Failed).
- **Streaming chat**, grounded in your documents via vector search, with per-source
  citations and a relevance-aware "answer directly / cautiously / don't know" framing.
- **Session management** — multiple conversations, auto-titled, renamed/deleted from a
  sidebar.
- **Live backend log stream and health dashboard** in the UI itself (DB, embedding
  model, and chat model status).

## Architecture

```mermaid
flowchart LR
    Browser["React SPA<br/>(chat, documents, logs, health)"] -->|HTTP + SSE| API["ASP.NET Core minimal API"]
    API --> SVC["Services layer<br/>ingestion · chunking · vector search · chat"]
    SVC --> DB[(Postgres + pgvector)]
    SVC --> Ollama["Ollama<br/>nomic-embed-text (embed) · phi4-mini (chat)"]
```

Full design write-up, including the trade-offs behind each choice, lives in
[`Documentation/`](Documentation/README.md) — start there, or open
[`Documentation/index.html`](Documentation/index.html) for a single-page visual guide.

## Tech stack

| Layer | Stack |
|---|---|
| Backend | .NET 10, ASP.NET Core minimal APIs, EF Core, Npgsql, `Pgvector.EntityFrameworkCore`, `Microsoft.Extensions.AI` + `Microsoft.Agents.AI` (Ollama-backed), Serilog |
| Frontend | React 19, Vite, TypeScript, React Router, Tailwind CSS v4, shadcn/ui |
| Data | PostgreSQL 16 + pgvector (HNSW cosine indexes) |
| LLM/Embeddings | Ollama, local — `nomic-embed-text` (768-dim) + `phi4-mini` |

## Quick start

**Prerequisites:** .NET 10 SDK, Node 20+, Docker, [Ollama](https://ollama.com) installed
and running.

```bash
# 1. Pull the models Ollama needs
ollama pull nomic-embed-text
ollama pull phi4-mini

# 2. Start Postgres (with pgvector)
docker compose up -d

# 3. Run the backend — applies EF Core migrations automatically on startup
cd src/Backend/Document-Rag.Api
dotnet run

# 4. Run the frontend, in a separate terminal
cd src/Frontend/document-rag-ui
npm install
npm run dev
```

The frontend dev server (`http://localhost:5173`) proxies `/api/*` to the backend
(`http://localhost:5240`). Open `http://localhost:5173`, upload a document, and start
chatting.

Connection strings, Ollama host/model names, and RAG tuning knobs (chunk size, relevance
thresholds, etc.) live in `src/Backend/Document-Rag.Api/appsettings.json`.

## Project structure

```
src/
  Backend/
    Document-Rag.Api/         ASP.NET Core host — Program.cs, endpoints, DI wiring, DTOs
    Document-Rag.Services/     Domain models, EF Core + migrations, ingestion/RAG/chat services
  Frontend/
    document-rag-ui/           React + Vite SPA
docker-compose.yml            Postgres + pgvector (only; API/frontend run locally, Ollama on host)
Documentation/                 Architecture docs + single-page HTML guide
```

## Documentation

See [`Documentation/README.md`](Documentation/README.md) for the full breakdown:
system overview, domain model, API reference, ingestion pipeline, RAG query pipeline,
persistence/infra, design decisions (pros/cons per choice), and the frontend. Or open
[`Documentation/index.html`](Documentation/index.html) for a single navigable page
covering all of it.
