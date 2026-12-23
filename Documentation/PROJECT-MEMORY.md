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

## Backend tests: xUnit v3, pure logic only

`src/Backend/Document-Rag.Tests` (xUnit v3 on Microsoft Testing Platform, enabled by the root `global.json`; in `Document-Rag.slnx`) covers `MarkdownBlockParser`,
`ChunkPacker`/`ChunkingService`, `PromptBuilder`/`TurnContext`, and `LogBuffer`. Run `dotnet test
src/Backend/Document-Rag.Tests`. Fixtures use `Options.Create(new RagOptions{...})` and
`NullLogger`; no mocking library.

**Why:** these are the pure, branch-heavy pieces; anything touching Postgres or Ollama is out of
scope (verification never starts Docker/Ollama).

**How to apply:** keep new tests on pure classes, `sealed`, with `Method_Condition_Result` names.
