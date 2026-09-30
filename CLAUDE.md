# Document-Rag — Working Agreement

## Rule 1 — No implementation without explicit permission (BLOCKING)

Do **not** write, modify, or delete any application/source/config code, run code-generating
commands (`dotnet new`, `npm create`, scaffolding, migrations), or otherwise begin implementing
**any** part of this project until the user has given explicit permission for that specific piece
of work.

- Permission is per-task and does not carry over. Approval to implement one sub-phase is not
  approval for the next.

## Rule 2 — No starting processes without asking (BLOCKING)

Do **not** start any long-running process — `dotnet run`, `npm run dev`, Docker containers,
background/watch tasks, etc. — without asking the user first, even if it seems needed to
verify a change. Always confirm before launching one, and don't assume a prior approval
carries over to a later turn.

## Project

Document-Rag is a local, single-user document RAG (retrieval-augmented generation) app:
upload documents, they get chunked and embedded, then a chat interface answers questions
grounded in those documents, citing sources. Everything runs locally — no cloud
dependency for inference or storage.

## Tech Stack

**Backend** — `src/Backend/Document-Rag.slnx`, two .NET 10 projects:
- `Document-Rag.Api` — ASP.NET Core minimal API host (`:5240`), routing/DI wiring only.
- `Document-Rag.Services` — class library; all business logic (ingestion, chunking, RAG,
  chat, session), EF Core `AppDbContext` + migrations, Serilog sink, background worker.
- PostgreSQL 16 + pgvector (`docker-compose.yml`) — single datastore for relational data
  and vector similarity search. API self-migrates on startup via EF Core migrations.
- Ollama on the host (`localhost:11434`) — embeddings (`nomic-embed-text`, 768-dim) and
  chat (`phi4-mini`).
- No Redis, no message broker: session/message caching is in-process `IMemoryCache`,
  ingestion queue is an in-process `Channel<long>`.

**Frontend** — `src/Frontend/document-rag-ui`, separate Vite/React project (not part of
the .NET solution):
- React 19, in-house History-API router (`src/lib/router.ts` + `components/Link.tsx`), Vite 8 (React Compiler enabled — no manual
  `useMemo`/`useCallback`).
- Tailwind CSS v4 + shadcn/ui (`@base-ui/react`, `class-variance-authority`).
- `react-markdown` (+ `remark-gfm`, `rehype-highlight`), `sonner`, `lucide-react`, Geist font.
  Dark mode and drag-and-drop upload are in-house (`theme-provider.tsx` + `lib/theme.ts`, `DocumentUpload.tsx`).
- No state-management library — local component/hook state only.
- Lint: `oxlint`.
- Dev server on `:5173`, proxies `/api/*` → `http://localhost:5240` (prefix stripped).

## Build / Run Commands

- Backend build: use `src/Backend/CleanAndRebuild.ps1` (Windows) or
  `src/Backend/CleanAndRebuild.sh` (macOS/Linux) — **not** raw `dotnet build`/`dotnet
  clean`. It kills any running `Document-Rag.Api` process and clears stale `bin/`/`obj/`
  before building `Document-Rag.slnx`, so build failures aren't masked by leftover
  binaries. Keep both scripts in sync if either changes.
- Backend run: `dotnet run` from `Document-Rag.Api` (not containerized).
- Datastore: `docker-compose.yml` runs Postgres+pgvector only.
- Frontend: standard Vite commands (`npm run dev`, etc.) from
  `src/Frontend/document-rag-ui`.

## Documentation

Detailed architecture analysis lives in `Documentation/` — start at
`Documentation/README.md` for the index. Covers: system overview, domain model, API
reference, ingestion pipeline, RAG query pipeline, persistence/infra, and design
decisions with pros/cons for each major choice. `Documentation/PROJECT-MEMORY.md` holds
working notes/conventions that aren't obvious from the code alone (e.g. which script to
use for builds) — check it before assuming.

## Pattern

Use S.O.L.I.D, YAGNI, DRY patterns always here, so that this project became testable out of the box.

## Naming Convention

For the naming convention, give the function name as what it is doing, Like, don't give ListAsync this type of bullshit naming, use c#, javascript, typescript standard function, variable naming convention. Use all the latest syntax for both the languages.


