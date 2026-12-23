# Testing

Automated tests cover the pure, branch-heavy backend logic — chunking, prompt building and the
log buffer. The Angular frontend has no automated tests yet (`ng build` with `strictTemplates`
is its check). Nothing in the test suites needs Docker, Postgres
or a model provider.

| Where | Runner | Command |
|---|---|---|
| `src/Backend/Document-Rag.Tests` | xUnit (in `Document-Rag.slnx`) | `dotnet test src/Backend/Document-Rag.Tests` — after `CleanAndRebuild.sh` |

The backend tests use xUnit v3 on Microsoft Testing Platform, which `global.json` in the repository root turns on for `dotnet test`.

GitHub Actions (`.github/workflows/ci.yml`) runs on every pull request and every push to `main`: backend build and tests, then the Angular app's build (which type-checks templates) in a separate job.

## Backend suite

The Tests project references `Document-Rag.Services` only. Fixtures use
`Options.Create(new RagOptions { … })` and `NullLogger`; there is no mocking library and no
database. Test classes are `sealed`, like the production code, with
`Method_Condition_Result` names.

| Test class | What it pins down |
|---|---|
| `MarkdownBlockParserTests` | Block kinds and heading levels; `#hashtag` is a paragraph; list continuation lines; tables; code fences (backtick, tilde, unclosed); blank lines and thematic breaks dropped; CRLF/CR equal to LF; empty input |
| `ChunkPackerTests` | Whole-document chunk with no path; nested and reset heading paths; text before the first heading; every chunk within the max and no text lost; overlap carried only when short; merging undersized chunks (shared path prefix, final tail, refusal when the merge would exceed the max); oversized paragraph, list, table (header repeated) and code (fences re-added); hard cut of a single huge token; `ChunkingService` honouring `RagOptions` |
| `PromptBuilderTests` | No chunks → null; confidence frame at the 0.2 / 0.35 boundaries and for keyword-only chunks; keyword-only chunks ignored when averaging; single- vs multi-source wording; heading-path labels; chunk order; history trimmed oldest-first to the `MaxHistoryTokens × 4` budget (exact fit kept, oversized message dropped); role mapping; final context-grounded question; `ToCitations` grouping, best-distance relevance, keyword fallback 0.5, sort order |
| `LogBufferTests` | Empty buffer; entries numbered from 1 in order; only entries after a sequence; caught-up reader gets nothing; a reader past the 1000-entry capacity gets the oldest still held; a resume point past the newest (API restart) gets everything held; concurrent appends keep sequences unique and contiguous; an appended entry's own sequence is ignored. |

## Frontend

The Angular app (`src/Frontend/document-rag-web`) has no tests yet. Its best candidates are the
pure modules: `shared/markdown.ts`, `core/chat-events.ts`, the upload checks in
`documents/documents-store.ts`, `logs/log-levels.ts` and `logs/log-filters.ts`.

## What is deliberately not covered

- Anything that needs Postgres — vector and full-text queries, the unique-index race on
  concurrent uploads, replace-on-upload. An in-memory EF provider cannot run `tsvector` or
  pgvector operators and would give false confidence, so these need a run against the real
  database.
- Document converters, `DocumentIngestionService`, `RetrievalService`, scan orchestration
  (`DocumentScanService`, verifier, classifier), the enricher, `ChatService`, the model
  provider adapter and the per-call time limits. Pure pieces among the untested code —
  `ReciprocalRankFusion`, `ChunkSelection`, `ScanResultBuilder`,
  `PdfLayout`, `TextWindower`, the JSON parsers — are the best next candidates.
- Retrieval quality — whether answers are good needs a sample document set and a fixed
  question list, not unit tests.

Tests pass against what the code does today. A green run shows behaviour is pinned, not that
the behaviour is right — for example, "overlap is carried only when the previous unit is
short" is asserted because the code does it.
