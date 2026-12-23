# document-rag-web

Angular 22 UI for Document-Rag.

## Stack

- Angular 22.3, standalone components, zoneless change detection, OnPush everywhere.
- State lives in signals: small `signal`/`computed` stores (`core/session-store.ts`,
  `chat/chat-store.ts`, `documents/documents-store.ts`), `httpResource` for read-only views
  (health, ingestion stats), signal forms (`form()` + `[formField]`) for the composer and rename
  inputs, `input()`/`output()`/`model()` for component APIs, `debounced()` for the log filter.
- Plain SCSS with CSS custom properties for light/dark themes. No Tailwind, no Angular Material.
- No third-party runtime packages beyond Angular itself:
  - markdown rendering is in-house (`shared/markdown.ts`, escapes all text before producing tags),
  - icons are inline SVG paths (`shared/icon.ts`),
  - toasts (`core/toast.ts`) and the confirm dialog (native `<dialog>`) are in-house.
- `HttpClient` uses the XHR backend (`withXhr()`) because only XHR reports upload progress;
  chat replies are a streamed POST and are read with `fetch` (`core/chat-stream.ts`).

## Pages

| Route | What it does |
|---|---|
| `/` | New chat. The first question creates the conversation. |
| `/chat/:sessionId` | A conversation: streamed replies, sources with relevance, Search / Scan all modes, stop, send again. |
| `/documents` | Drag-and-drop upload with progress, live indexing status (polls while anything is queued or indexing), retry, delete, ingestion counts. |
| `/logs` | Live console over SSE (`/logs/stream`): level filters with counts, text filter, conversation filter, pause/resume, download, clear, tail-follow. |
| `/health` | Database and model status. |

## Commands

- `npm run build`: production build to `dist/`
- `npm start`: dev server on `:5173`. It proxies `/api/*` to `http://localhost:5240` and strips
  the prefix (`proxy.conf.json`).
