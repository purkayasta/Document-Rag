# Frontend

`src/Frontend/document-rag-ui` — a separate Vite/React project (not part of the .NET
solution), the UI for chatting with documents, managing uploads, and observing the
backend (logs, health).

## Stack

- **React 19.3** + **TypeScript 7**, with a small in-house router built on the History
  API: `src/lib/router.ts` (`usePathname` via `useSyncExternalStore` on `popstate`;
  `navigate` = `history.pushState` + a synthetic `popstate`), `src/components/Link.tsx`
  (an `<a>` that navigates client-side; modified/middle clicks fall through to the
  browser), and `src/lib/matchPath.ts` for `/chat/:sessionId`-style params. It replaced
  react-router to cut ~90 kB from the entry chunk — the app only needs path matching and
  links, no loaders/actions/blocking.
- **Vite 8** as the build tool, with the React Compiler enabled
  (`reactCompilerPreset()` from `@vitejs/plugin-react`, run through `@rolldown/plugin-babel`;
  backed by `babel-plugin-react-compiler`) — no manual `useMemo`/
  `useCallback` idiom required for this codebase's components.
- **Tailwind CSS v4** (`@tailwindcss/vite`) + **shadcn/ui** components (`components.json`
  present) built on `@base-ui/react`, `class-variance-authority`, `clsx`/`tailwind-merge`.
- `react-markdown` + `remark-gfm` + `rehype-highlight` render assistant replies (styled
  with `@tailwindcss/typography`; `hljs-*` token colors for light and dark live in
  `index.css`); they live in the lazily loaded `MarkdownContent` chunk.
- Font: bundled Geist (`@fontsource-variable/geist`, imported in `index.css`), no external
  font requests.
- `sonner` (toasts), `lucide-react` (icons). Theming and drag-and-drop upload are
  in-house (see [Theming](#theming) and [Documents UX](#documents-ux)) — no
  `next-themes`/`react-dropzone`.
- No state-management library — local component/hook state only, no Redux/Zustand/React
  Query. Matches the app's scope: a handful of pages, no complex shared client state.
- Lint: `oxlint` (`.oxlintrc.json`: react/typescript/oxc plugins, `rules-of-hooks` as
  error, `only-export-components` as warn — turned off for the generated
  `src/components/ui/**`).

## Scripts

| Script | Command | Purpose |
|---|---|---|
| `npm run dev` | `vite` | Dev server on `:5173` with the `/api` proxy |
| `npm run build` | `tsc -b && vite build` | Type-check, then production bundle to `dist/` |
| `npm run lint` | `oxlint` | Lint |
| `npm run preview` | `vite preview` | Serve the built bundle |
| `npm test` | `node --test src/**/*.test.ts` | Node's built-in test runner (native TS type stripping, no test framework); `src/lib/matchPath.test.ts` and `src/services/ChatEvent.test.ts` |

## Routes (`src/routes.ts`)

`main.tsx` renders `ThemeProvider` → `RootLayout` + `Toaster`. `RootLayout` resolves the
current route with `useCurrentRoute()` (first match in the route table, else
`NotFoundPage`) and renders its page inside a `<Suspense>` — each page is
`React.lazy`-loaded, so it ships as its own chunk. Pages receive `PageProps` (`params`,
`onReplyCompleted`):

| Route | Page | Purpose |
|---|---|---|
| `/` | `ChatPage` | New/default chat |
| `/chat/:sessionId` | `ChatPage` | A specific conversation |
| `/documents` | `DocumentsPage` | Upload, list, delete documents |
| `/logs` | `LogsPage` | Live backend log stream |
| `/health` | `HealthPage` | DB / embedding / chat / enrichment model status |
| anything else | `NotFoundPage` | "Page not found" screen with the bad path and a link back to chat |

## Layout

```mermaid
flowchart TD
    RootLayout --> Header["Header markup (inline in RootLayout.tsx):<br/>brand, nav links, dark-mode toggle, mobile menu"]
    RootLayout --> Sidebar["Sidebar (desktop aside / mobile Sheet drawer)<br/>New Chat button + SessionList"]
    RootLayout --> Outlet["useCurrentRoute() → current page"]
    Sidebar -->|useSessions, lifted to RootLayout| Outlet
```

`useSessions` (session list state — select/rename/delete) lives at the `RootLayout`
level, above the rendered page, and is threaded down into `Sidebar` — this is why
renaming or deleting a session from the sidebar is reflected immediately regardless of
which page is currently open. Its `generateTitle` is passed to pages as
`onReplyCompleted`: after a chat reply finishes, a session still titled
`New Conversation…` gets an LLM-generated title (`POST /sessions/{id}/title`) and the list
refreshes. Deleting the open session navigates back to `/`.

## Talking to the backend

- `vite.config.ts` proxies `/api/*` to `http://localhost:5240` (the backend's default
  port), stripping the `/api` prefix — so the frontend dev server never needs CORS
  workarounds or a hardcoded absolute backend URL.
- Most services (`healthService.ts`, `documentService.ts`, `sessionService.ts`,
  `messageService.list`, `logService.since`) go through a shared `http()` helper in
  `services/http.ts`, which throws with the backend's `{ error }` message on non-2xx.
  Two exceptions besides streaming chat: `documentService.upload` uses `XMLHttpRequest`
  (for upload progress events), and `logService.stream` uses `EventSource` on
  `GET /api/logs/stream`.
- `messageService.ts`'s `send(sessionId, content, mode, handlers, signal)` is the one
  exception: it can't use `EventSource` (which only supports GET), so it issues a raw
  `fetch(POST /api/sessions/{id}/messages)` with `{ content, mode }` and manually reads the
  `text/event-stream` response body. The framing is a pure function, `parseChatEvents` in
  `services/ChatEvent.ts`: it splits buffered text on `\n\n`, keeps the unfinished tail for
  the next read, strips the `data: ` prefix and skips malformed frames. `send` then
  dispatches each event (`token` → `onToken`, `progress` → `onProgress`, `done` → `onDone`;
  an `error` event throws). See [03-api-reference.md](03-api-reference.md) for the exact
  event shapes.

## Chat streaming UX (`useMessages.ts`)

State is tagged with the session it belongs to, and everything the hook returns
(`messages`, `loading`, `sending`, `failedContent`) is derived for the *current* session.
The initial message load is cancelled on session change, and stream updates are applied
only if their session is still the loaded one — so switching conversations mid-stream
never shows another session's messages or leaks its tokens. `ChatPage` keys
`MessageList` by session so its scroll-follow state resets per conversation.

1. On `sendMessage`, the user's message and an empty placeholder assistant message are
   appended optimistically (both with negative local IDs, before the server has
   responded).
2. `messageService.send`'s `onToken` callback appends streamed text to that placeholder
   as tokens arrive — `MessageBubble.tsx` renders an empty assistant bubble as a 3-dot
   typing indicator, then renders content through the lazily loaded `MarkdownContent`
   (Suspense fallback: the same text as plain pre-wrapped paragraph). `MessageList`
   auto-scrolls only while the user is near the bottom, otherwise shows a
   "Jump to latest" button.
3. `onDone` replaces the placeholder's local ID with the real server `messageId` and
   attaches `citations`, `promptTokens`/`completionTokens`/`searchTokens`. `MessageBubble`
   renders citations as source badges (filename + relevance %, marked "no longer available" once
   the document is deleted or replaced) below the answer, and a
   combined token-usage footer.
4. On failure the optimistic pair is removed, a toast is shown, and `ChatPage` shows a
   "Message failed to send" banner with a Retry button (`retryLastMessage`).

**Empty replies never leave a loader behind.** A `noContext` reply streams no tokens, and a
model can also return nothing. On `done`, `getFinalAnswerContent` (in `services/ChatEvent.ts`)
keeps whatever streamed, or else substitutes the no-context message or "The model returned an
empty response.", so the placeholder bubble never stays an empty typing indicator. The
no-context text mirrors `PromptBuilder.NoContextAnswer`, so a reload shows the same wording.

## Search / Scan toggle and scan progress

`MessageInput` has a Search / Scan toggle built from the existing `Button` (`aria-pressed`),
with a one-line hint that scan is for "how many" / "list all" questions; the chosen mode is
sent with the message and remembered with a failed send so Retry reuses it. In scan mode the
backend sends `progress` events while it verifies documents; `useMessages` keeps them per
session (`scanProgress`) and `ChatPage` shows a `Progress` bar ("Verified 12 of 30") with a
Cancel button above the input. Cancel aborts the fetch (the backend treats it as a
disconnect), removes the two local bubbles and toasts "Scan cancelled". The Cancel button
appears with the first progress event, so it is not available during the initial search or
classification. The result is Markdown, rendered like any answer, with citations as source
badges.

## Documents UX

`DocumentUpload.tsx` is a native `<input type="file" multiple>` inside a `<label>` plus
`dragover`/`dragleave`/`drop` handlers on the card; files are filtered client-side to
`.pdf`/`.docx`/`.txt`/`.md` and each is uploaded separately.

`DocumentsPage` → `useDocuments()` hook tracks in-flight upload progress alongside the
persisted document list, and pages through the backend's paginated `/documents` endpoint
(loads page 1 up front, exposes `hasMore`/`loadMore` for the rest). While any document is
`Pending`/`Processing`, it polls for updates every 2s so status transitions show up
without a manual refresh. `DocumentList`/`DocumentItem` render in-progress uploads (name +
progress bar) above completed documents (status icon, hover-reveal delete),
and a hover-reveal retry action + inline error message for `Failed` documents
(`retryDocument` → `POST /documents/{id}/retry`). This mirrors the backend's
sync-accept/async-process split ([04-ingestion-pipeline.md](04-ingestion-pipeline.md)) —
the UI shows a document the moment upload completes, then reflects
`Pending → Processing → Completed/Failed` as the backend catches up.

## Sessions pagination

`useSessions()` mirrors the same pattern for `/sessions`: loads the first page, exposes
`hasMore`/`loadMore` to fetch subsequent pages and append them to the in-memory list.

## Logs UX

`LogsPage` subscribes to the SSE log stream (`EventSource`), keeping the newest 1000
entries in memory (with a Clear button). It derives the set of distinct sessions present in the buffered log stream
(`sessionId`/`sessionName` on `LogEntry`) and renders one filter button per session
alongside the existing log-level filters, so a chat turn's ingestion/RAG/error output can
be isolated from the rest of the stream.

## Theming

`components/theme-provider.tsx` holds `light | dark | system` in React context (default
`system`, persisted to `localStorage` under `document-rag-theme`) and applies the resolved
`light`/`dark` class to `<html>`; Tailwind's `dark` variant keys off that class.
`useTheme()` (`lib/theme.ts`) reads it — used by `mode-toggle.tsx` (header dropdown) and
the sonner `Toaster` wrapper (`components/ui/sonner.tsx`).

## Initial-fetch cancellation

Effects that fetch on mount (`useSessions`, `useMessages`, `HealthPage`) use a
`cancelled` flag in the effect cleanup so a late response can't set state after unmount or
a session switch (and StrictMode's double-mount doesn't double-apply results).

## Design-system note

`components/ui/*` is the standard shadcn/ui generated set (alert-dialog, badge, button,
card, dialog, dropdown-menu, input, progress, scroll-area, separator, sheet, skeleton,
sonner, textarea, tooltip) — these are copied-in, editable components, not an installed
dependency, which is the standard shadcn/ui approach and why they show up as ordinary
source files instead of a package import.
