# Document-Rag — Documentation Index

Architecture analysis of the current codebase (backend: `src/Backend`, frontend:
`src/Frontend/document-rag-web`, Angular). Each file below covers one slice of the system: what
exists, why it was built that way, and the trade-offs of the choice made.

| File | Covers |
|---|---|
| [01-system-overview.md](01-system-overview.md) | Full-stack + backend architecture, project layout, request lifecycle |
| [02-domain-model.md](02-domain-model.md) | Entities, relationships, ER diagram, schema |
| [03-api-reference.md](03-api-reference.md) | Every HTTP endpoint, verbs, request/response shapes |
| [04-ingestion-pipeline.md](04-ingestion-pipeline.md) | Upload → convert → structure-aware chunk → enrich (summary + facts) → embed pipeline; duplicate and replace rules |
| [05-rag-query-pipeline.md](05-rag-query-pipeline.md) | Hybrid retrieval, prompt construction, streaming answers, scan mode, configuration |
| [06-persistence-and-infra.md](06-persistence-and-infra.md) | Postgres/pgvector schema, migrations, docker-compose, logging, caching |
| [07-design-decisions.md](07-design-decisions.md) | Key design choices, alternatives considered, pros/cons |
| [08-frontend.md](08-frontend.md) | Angular UI: zoneless + signals stack, routes, chat streaming, scan toggle, in-house Markdown rendering, upload UX, live log console, theming, scripts |
| [09-testing.md](09-testing.md) | xUnit suite: what is covered and what deliberately is not; the Angular app has no tests yet |
| [PROJECT-MEMORY.md](PROJECT-MEMORY.md) | Working notes and conventions not obvious from the code alone |

For a single-page visual guide (overview + tabbed detail, mermaid diagrams), open
[../docs/index.html](../docs/index.html) in a browser.

