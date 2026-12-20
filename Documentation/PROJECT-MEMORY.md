# Project Memory

Working notes for whoever (human or Claude) picks up this repo — decisions and
conventions that aren't obvious from reading the code once, kept here instead
of `CLAUDE.md` so they survive independently of the working agreement.

## Build script, not raw `dotnet build`

Use `src/Backend/CleanAndRebuild.ps1` (Windows) or `src/Backend/CleanAndRebuild.sh`
(macOS/Linux) instead of calling `dotnet build`/`dotnet clean` directly.

**Why:** the script stops any running `Document-Rag.Api` process, deletes stray
`bin/`/`obj/` folders, then runs `dotnet clean` + `dotnet build` against
`Document-Rag.slnx`. A plain `dotnet build` skips the process-kill and
stale-artifact cleanup, which can mask real build issues behind leftover
binaries.

**How to apply:** pick the script matching the current OS. If the two scripts'
logic ever diverges, update both in the same change.

## Frontend tests run on plain Node, no framework

`npm test` is `node --test src/**/*.test.ts` — Node strips TypeScript types natively, so
there is no Vitest/Jest. Test files are excluded from `tsconfig.app.json` (they use
`node:test`/`node:assert` types, which the app build doesn't load).

**Why:** the unit-tested frontend logic is small and pure (`matchPath`, `parseChatEvents`); a test
framework would be the heaviest dev dependency in the project for so few tests.

**How to apply:** requires Node 22.18+. Keep tested logic in plain `.ts` modules without
JSX or `@/` path aliases (Node doesn't resolve them); import with a relative path and the
`.ts` extension. Revisit a framework only when component/DOM tests are needed.

## TypeScript is pinned with `~`, not `^`

`typescript` in `package.json` uses a tilde range (patch updates only).

**Why:** TypeScript minor releases can introduce new type errors; the build (`tsc -b`)
should only change when someone upgrades it deliberately.

**How to apply:** after `npm install typescript@latest`, restore the `~` prefix.

## shadcn `ui/` files are exempt from `only-export-components`

`.oxlintrc.json` turns the rule off for `src/components/ui/**`.

**Why:** shadcn generates files like `button.tsx` that export both a component and its
`*Variants` helper, and other shadcn components import those helpers. Hand-splitting
them would break the next `shadcn add`.

**How to apply:** everywhere else, keep components and hooks/helpers in separate files.

## Backend tests: xUnit v3, pure logic only

`src/Backend/Document-Rag.Tests` (xUnit v3 on Microsoft Testing Platform, enabled by the root `global.json`; in `Document-Rag.slnx`) covers `MarkdownBlockParser`,
`ChunkPacker`/`ChunkingService`, and `PromptBuilder`/`TurnContext`. Run `dotnet test
src/Backend/Document-Rag.Tests`. Fixtures use `Options.Create(new RagOptions{...})` and
`NullLogger`; no mocking library.

**Why:** these are the pure, branch-heavy pieces; anything touching Postgres or Ollama is out of
scope (verification never starts Docker/Ollama).

**How to apply:** keep new tests on pure classes, `sealed`, with `Method_Condition_Result` names.
