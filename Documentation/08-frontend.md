# Frontend

`src/Frontend/document-rag-ui` — a separate Vite/React project (not part of the .NET
solution), the UI for chatting with documents, managing uploads, and observing the
backend (logs, health).

## Stack

- **React 19** + **react-router v8** (`createBrowserRouter`) for client-side routing.
- **Vite 8** as the build tool, with the React Compiler enabled
  (`babel-plugin-react-compiler` via `@rolldown/plugin-babel`) — no manual `useMemo`/
  `useCallback` idiom required for this codebase's components.
- **Tailwind CSS v4** (`@tailwindcss/vite`) + **shadcn/ui** components (`components.json`
  present) built on `@base-ui/react`, `class-variance-authority`, `clsx`/`tailwind-merge`.
- `react-dropzone` (file upload), `react-markdown` (chat message rendering), `sonner`
  (toasts), `next-themes` (dark mode), `lucide-react` (icons).
- No state-management library — local component/hook state only, no Redux/Zustand/React
  Query. Matches the app's scope: a handful of pages, no complex shared client state.
- Lint: `oxlint`.

## Routes (`src/routes.tsx`)

All routes render inside `RootLayout`:

| Route | Page | Purpose |
|---|---|---|
| `/` | `ChatPage` | New/default chat |
| `/chat/:sessionId` | `ChatPage` | A specific conversation |
| `/documents` | `DocumentsPage` | Upload, list, delete documents |
| `/logs` | `LogsPage` | Live backend log stream |
| `/health` | `HealthPage` | DB / embedding model / chat model status |

## Layout

```mermaid
flowchart TD
    RootLayout --> Header["Header markup (inline in RootLayout.tsx):<br/>brand, nav links, dark-mode toggle, mobile menu"]
    RootLayout --> Sidebar["Sidebar (desktop aside / mobile Sheet drawer)<br/>New Chat button + SessionList"]
    RootLayout --> Outlet["<Outlet/> → current page"]
    Sidebar -->|useSessions, lifted to RootLayout| Outlet
```

`useSessions` (session list state — select/rename/delete) lives at the `RootLayout`
level, above the router outlet, and is threaded down into `Sidebar` — this is why
renaming or deleting a session from the sidebar is reflected immediately regardless of
which page is currently open.

## Talking to the backend

- `vite.config.ts` proxies `/api/*` to `http://localhost:5240` (the backend's default
  port), stripping the `/api` prefix — so the frontend dev server never needs CORS
  workarounds or a hardcoded absolute backend URL.
- Most services (`healthService.ts`, `documentService.ts`, `sessionService.ts`) go
  through a shared `http()` helper in `services/http.ts`.
- `messageService.ts`'s `send()` is the one exception: it can't use `EventSource` (which
  only supports GET), so it issues a raw `fetch(POST /api/sessions/{id}/messages)` and
  manually reads the `text/event-stream` response body — splitting on `\n\n`, stripping
  the `data: ` prefix, and JSON-parsing each event (`{type:"token"}` /
  `{type:"done", ...}`) as it arrives. See [03-api-reference.md](03-api-reference.md) for
  the exact event shapes this is parsing.

## Chat streaming UX (`useMessages.ts`)

1. On `sendMessage`, the user's message and an empty placeholder assistant message are
   appended optimistically (both with negative local IDs, before the server has
   responded).
2. `messageService.send`'s `onToken` callback appends streamed text to that placeholder
   as tokens arrive — `MessageBubble.tsx` renders an empty assistant bubble as a 3-dot
   typing indicator, then switches to `ReactMarkdown` rendering once content exists.
3. `onDone` replaces the placeholder's local ID with the real server `messageId` and
   attaches `promptTokens`/`completionTokens`, shown as a small footer on the bubble.

## Documents UX

`DocumentsPage` → `useDocuments()` hook tracks in-flight upload progress alongside the
persisted document list. `DocumentList`/`DocumentItem` render in-progress uploads (name +
progress bar) above completed documents (tag badges, hover-reveal delete). This mirrors
the backend's sync-accept/async-process split
([04-ingestion-pipeline.md](04-ingestion-pipeline.md)) — the UI shows a document the
moment upload completes, then reflects `Pending → Processing → Completed/Failed` as the
backend catches up.

## Design-system note

`components/ui/*` is the standard shadcn/ui generated set (alert-dialog, badge, button,
card, dialog, dropdown-menu, input, progress, scroll-area, separator, sheet, skeleton,
sonner, textarea, tooltip) — these are copied-in, editable components, not an installed
dependency, which is the standard shadcn/ui approach and why they show up as ordinary
source files instead of a package import.
