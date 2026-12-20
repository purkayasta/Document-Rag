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

Do **not** start any long-running process — `dotnet run`, `npm run dev`, Docker containers,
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
  (`Endpoints/`, `Dtos/`, `Middlewares/`, `Configurations/`).
- `Document-Rag.Services` — class library, organised by feature (`Chat/`, `Sessions/`,
  `Documents/`, `Ingestion/`, `Retrieval/`, `Scan/`, `Health/`, `Ai/`); data-only records go
  in `Models/`, EF entities in `Infrastructure/Entities/`. Holds all business logic (ingestion, conversion,
  chunking, enrichment, vector search, prompt building, chat, sessions), EF Core
  `AppDbContext` + migrations, Serilog sink, background ingestion worker.
- `Document-Rag.Tests` — xUnit v3 (Microsoft Testing Platform, enabled by `global.json`) unit tests for pure logic (chunking, prompt building); no DB, Docker or
  Ollama. Run with `dotnet test src/Backend/Document-Rag.Tests`.
- PostgreSQL 16 + pgvector (`docker-compose.yml`) — single datastore for relational data
  and vector similarity search. API self-migrates on startup via EF Core migrations.
- Ollama on the host (`localhost:11434`) via `Microsoft.Extensions.AI` +
  `Microsoft.Agents.AI` — embeddings (`qwen3-embedding:4b`, 1536-dim) chat (`qwen3.5:9b-mlx`,
  thinking off) and document summaries (`qwen3.5:4b-mlx`).
- Document converters: PDF (PdfPig), DOCX (OpenXml), TXT, Markdown. Uploads capped at 15 MB.
- No Redis, no message broker, no session cache: sessions and messages are read straight from
  Postgres, and the ingestion queue is an in-process `Channel<long>`.

**Frontend** — `src/Frontend/document-rag-ui`, separate Vite/React project (not part of
the .NET solution):
- React 19, TypeScript 7, Vite 8 with the React Compiler — no manual `useMemo`/`useCallback`.
- Routing is in-house (no react-router): `src/lib/router.ts` (`usePathname`, `navigate`),
  `src/components/Link.tsx`, `src/lib/matchPath.ts`, route table in `src/routes.ts`. Pages
  are `React.lazy`-loaded; unknown URLs fall back to `NotFoundPage`.
- Tailwind CSS v4 + shadcn/ui (`@base-ui/react`, `class-variance-authority`); files in
  `src/components/ui/` are shadcn-generated — prefer regenerating over hand-editing.
- Assistant replies render through the lazily loaded `MarkdownContent` (`react-markdown` +
  `remark-gfm` + `rehype-highlight`, styled with `@tailwindcss/typography`).
- `sonner` (toasts), `lucide-react` (icons), bundled Geist font. Dark mode
  (`theme-provider.tsx` + `lib/theme.ts`) and drag-and-drop upload (`DocumentUpload.tsx`)
  are in-house.
- No state-management library — local component/hook state only.
- Lint: `oxlint` (`.oxlintrc.json`). Tests: `node --test` (no framework).
- Dev server on `:5173`, proxies `/api/*` → `http://localhost:5240` (prefix stripped).

## Build / Run / Verify Commands

- Backend build: use `src/Backend/CleanAndRebuild.ps1` (Windows) or
  `src/Backend/CleanAndRebuild.sh` (macOS/Linux) — **not** raw `dotnet build`/`dotnet
  clean`. It kills any running `Document-Rag.Api` process and clears stale `bin/`/`obj/`
  before building `Document-Rag.slnx`, so build failures aren't masked by leftover
  binaries. Keep both scripts in sync if either changes.
- Backend run: `dotnet run` from `Document-Rag.Api` (not containerized) — ask first (Rule 2).
- Datastore: `docker-compose.yml` runs Postgres+pgvector only — ask first (Rule 2).
- Backend tests: `dotnet test src/Backend/Document-Rag.Tests` (after `CleanAndRebuild`).
- Frontend, from `src/Frontend/document-rag-ui`: `npm run build` (type-check + bundle),
  `npm run lint`, `npm test`. `npm run dev` only with permission (Rule 2).
- Verification is build/lint/test only — don't spin up Docker or Ollama to test a change.

## Conventions

- **Seal by default:** every non-abstract C# class/record is `sealed`, except EF entities in
  `Infrastructure/Entities/` and `AppDbContext`.
- **Replaceable components:** embedding, vector search, prompt building, and the chat LLM
  stay behind separate interfaces so each can be swapped independently — never merge them.
- **Keep `Document-Rag.Api.http` in sync** whenever an endpoint is added or changed.
- **Microsoft Agent Framework 1.29:** conversation state uses `AgentSession` (older docs
  and samples say `AgentThread`).
- **Frontend:** a file exports either components or non-component code (hooks, helpers),
  not both, so Fast Refresh keeps working. Async effects must be cancellable (ignore late
  results after cleanup); derive state instead of resetting it inside effects.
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
