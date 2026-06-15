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
