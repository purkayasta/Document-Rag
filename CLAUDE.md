# Document-Rag — Working Agreement

## Rule 1 — No implementation without explicit permission (BLOCKING)

Do **not** write, modify, or delete any application/source/config code, run code-generating
commands (`dotnet new`, `npm create`, scaffolding, migrations), or otherwise begin implementing
**any** part of this project until the user has given explicit permission for that specific piece
of work.

- Planning, analysis, reading, searching, and editing files **inside `Plan/`** (or this file) are allowed without asking.
- Everything else — creating projects, adding source files, editing `src/**`, Dockerfiles,
  `docker-compose.yml`, package installs, DB scripts — requires the user to say so first.
- When you believe implementation is the next step, **stop and ask**. Propose what you intend to
  build and wait for an explicit "yes" before touching anything outside `Plan/`.
- Permission is per-task and does not carry over. Approval to implement one sub-phase is not
  approval for the next.

## Project

The design lives in `Plan/` (`overview.md` + `phase-*.md`). Build strictly phase by phase,
sub-phase by sub-phase, only on explicit approval of each.

## Reference docs

- `RAG-PIPELINE-MINDMAP.md` — deep dive on the AI/RAG pipeline (chunking, embedding,
  pgvector storage, retrieval, LLM pass-down), with Mermaid system-flow diagrams. Browsable
  HTML version at `KT/rag-pipeline-deepdive.html`.

## Pattern

Use S.O.L.I.D patterns always here, so that this project became testable out of the box.

## Naming Convention

For the naming convention, give the function name as what it is doing, Like, don't give ListAsync this type of bullshit naming, use c#, javascript, typescript standard function, variable naming convention. Use all the latest syntax for both the languages.


