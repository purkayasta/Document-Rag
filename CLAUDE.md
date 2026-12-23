# Document-Rag — Working Agreement

## Rule 1 — No implementation without explicit permission (BLOCKING)

Do **not** write, modify, or delete any application/source/config code, run code-generating
commands (`dotnet new`, `npm create`, scaffolding, migrations), or otherwise begin implementing
**any** part of this project until the user has given explicit permission for that specific piece
of work.

- Permission is per-task and does not carry over. Approval to implement one sub-phase is not
  approval for the next.
- When asked to "plan" or "analyze", produce the plan/analysis only — no code.

## Rule 2 — No starting processes without asking (BLOCKING)

Do **not** start any long-running process — `dotnet run`, `npm start`, Docker containers,
background/watch tasks, etc. — without asking the user first, even if it seems needed to
verify a change. Always confirm before launching one, and don't assume a prior approval
carries over to a later turn. Verify changes with builds, lint, and tests instead.

## Project

Document-Rag is a local, single-user document RAG (retrieval-augmented generation) app:
upload documents, they get chunked and embedded, then a chat interface answers questions
grounded in those documents, citing sources. Everything runs locally — no cloud
dependency for inference, storage, or fonts/assets.

## Tech Stack

**Backend** — `src/Backend/Document-Rag.slnx`, three .NET 11 projects:
- `Document-Rag.Api` — ASP.NET Core minimal API host (`:5240`), routing/DI wiring only
  (`Endpoints/`, `Dtos/`, `Middlewares/`, `Configurations/`, `Logging/`).
- `Document-Rag.Services` — class library, organised by feature (`Chat/`, `Sessions/`,
  `Documents/`, `Ingestion/`, `Retrieval/`, `Scan/`, `Health/`, `Ai/`); data-only records go
  in `Models/`, EF entities in `Infrastructure/Entities/`. Holds all business logic (ingestion, conversion,
  chunking, enrichment, vector search, prompt building, chat, sessions), EF Core
  `AppDbContext` + migrations, the in-memory log buffer behind the live log stream, background
  ingestion worker. The Serilog sink that feeds the log buffer lives in the API project
  (`Logging/`), so Services has no Serilog dependency.
- `Document-Rag.Tests` — xUnit v3 (Microsoft Testing Platform, enabled by `global.json`) unit tests for pure logic (chunking, prompt building); no DB, Docker or
  Ollama. Run with `dotnet test src/Backend/Document-Rag.Tests`.
- PostgreSQL 19 + pgvector (`docker-compose.yml`, image `pgvector/pgvector:pg19`) — single datastore for relational data
  and vector similarity search. API self-migrates on startup via EF Core migrations.
- Ollama on the host (`localhost:11434`) via `Microsoft.Extensions.AI` +
  `Microsoft.Agents.AI` — embeddings (`qwen3-embedding:4b`, 1536-dim) chat (`qwen3.5:9b-mlx`,
  thinking off) and document summaries (`qwen3.5:4b-mlx`).
- Document converters: PDF (PdfPig), DOCX (OpenXml), TXT, Markdown. Uploads capped at 15 MB.
- No Redis, no message broker, no session cache: sessions and messages are read straight from
  Postgres, and the ingestion queue is an in-process `Channel<long>`.

**Frontend** — `src/Frontend/document-rag-web`, separate Angular project (not part of the
.NET solution).
- Angular 22, standalone components, zoneless (`provideZonelessChangeDetection()`, no
  `zone.js`), `OnPush` everywhere, built-in control flow, lazy `loadComponent` routes.
- Signals for all state: small `signal`/`computed` stores (`core/session-store.ts`,
  `chat/chat-store.ts`, `documents/documents-store.ts`, `logs/log-stream.ts`), `httpResource`
  for read-only views, signal forms (`form()` + `[formField]`), `input()`/`output()`/`model()`.
- Plain SCSS with CSS custom properties (light/dark) — no Tailwind, no Angular Material.
- No third-party runtime packages beyond Angular/RxJS/tslib: Markdown rendering
  (`shared/markdown.ts`, escapes before building tags), icons, toasts and the confirm dialog
  (native `<dialog>`) are in-house. Check for a platform or Angular feature before adding one.
- `HttpClient` uses `withXhr()` (upload progress); chat replies stream through `fetch`; the
  log console uses `EventSource`.
- Dev server on `:5173`, proxies `/api/*` → `http://localhost:5240` (prefix stripped,
  `proxy.conf.json`).

## Build / Run / Verify Commands

- Backend build: use `src/Backend/CleanAndRebuild.ps1` (Windows) or
  `src/Backend/CleanAndRebuild.sh` (macOS/Linux) — **not** raw `dotnet build`/`dotnet
  clean`. It kills any running `Document-Rag.Api` process and clears stale `bin/`/`obj/`
  before building `Document-Rag.slnx`, so build failures aren't masked by leftover
  binaries. Keep both scripts in sync if either changes.
- Backend run: `dotnet run` from `Document-Rag.Api` (not containerized) — ask first (Rule 2).
- Datastore: `docker-compose.yml` runs Postgres+pgvector only — ask first (Rule 2).
- Backend tests: `dotnet test src/Backend/Document-Rag.Tests` (after `CleanAndRebuild`).
- Frontend, from `src/Frontend/document-rag-web`: `npm run build` (type-checks templates and
  bundles). `npm start` only with permission (Rule 2). No frontend tests yet.
- Verification is build/lint/test only — don't spin up Docker or Ollama to test a change.
- **Before every commit, check both stacks for vulnerable packages** and report the results to
  the user (or confirm none were found) before asking to commit:
  - Backend: `dotnet list src/Backend/Document-Rag.slnx package --vulnerable --include-transitive`
  - Frontend, from `src/Frontend/document-rag-web`: `npm audit`
  Don't fix findings (upgrades, `npm audit fix`) without asking — that is a dependency change.

## Conventions

- **Seal by default:** every non-abstract C# class/record is `sealed`, except EF entities in
  `Infrastructure/Entities/` and `AppDbContext`.
- **Replaceable components:** embedding, vector search, prompt building, and the chat LLM
  stay behind separate interfaces so each can be swapped independently — never merge them.
- **Keep `Document-Rag.Api.http` in sync** whenever an endpoint is added or changed.
- **Microsoft Agent Framework 1.29:** conversation state uses `AgentSession` (older docs
  and samples say `AgentThread`).
- **Frontend:** derive state with `computed` instead of copying it in effects; effects only
  for side effects, with `onCleanup` for timers/connections. Async work must ignore late
  results (a request token or the owning id), never update "the last item".
- **Dependencies:** check for an existing package, platform feature, or small in-house
  helper before adding a new dependency; keep the frontend entry chunk lean and lazy-load
  heavy, page-specific libraries.
- **NuGet versions are centralized** (Central Package Management): every version lives in
  `src/Backend/Directory.Packages.props` as a `<PackageVersion>`; `.csproj` files use
  `<PackageReference Include="…" />` with no `Version`.

## Documentation

Detailed architecture analysis lives in `Documentation/` — start at
`Documentation/README.md` for the index (`docs/index.html` is the single-page
visual version). Covers: system overview, domain model, API reference, ingestion
pipeline, RAG query pipeline (hybrid search + scan mode), persistence/infra, design decisions
with pros/cons, the frontend, and testing. `Documentation/PROJECT-MEMORY.md` holds working notes/conventions that aren't
obvious from the code alone — check it before assuming. Update the relevant docs in the
same change as the code they describe.

## Pattern

Always apply SOLID, YAGNI, and DRY, so the project stays testable out of the box.

## Naming Convention

Name functions for what they do — no vague names like `ListAsync`; prefer
`GetSessionsPageAsync`-style names that state the action and subject. Follow the standard
C#, JavaScript, and TypeScript naming conventions for functions and variables, and use the
latest language syntax in both stacks.
