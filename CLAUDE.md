# Document-Rag — Working Agreement

## Rule 1 — No implementation without explicit permission (BLOCKING)

Do **not** write, modify, or delete any application/source/config code, run code-generating
commands (`dotnet new`, `npm create`, scaffolding, migrations), or otherwise begin implementing
**any** part of this project until the user has given explicit permission for that specific piece
of work.

- Permission is per-task and does not carry over. Approval to implement one sub-phase is not
  approval for the next.

## Project

## Documentation

Detailed architecture analysis lives in `Documentation/` — start at
`Documentation/README.md` for the index. Covers: system overview, domain model, API
reference, ingestion pipeline, RAG query pipeline, persistence/infra, and design
decisions with pros/cons for each major choice. `RAG-PIPELINE-MINDMAP.md` at the repo
root has a deeper token-by-token walkthrough of the AI/RAG internals specifically.

## Pattern

Use S.O.L.I.D, YAGNI, DRY patterns always here, so that this project became testable out of the box.

## Naming Convention

For the naming convention, give the function name as what it is doing, Like, don't give ListAsync this type of bullshit naming, use c#, javascript, typescript standard function, variable naming convention. Use all the latest syntax for both the languages.


