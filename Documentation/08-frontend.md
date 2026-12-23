# Frontend

`src/Frontend/document-rag-web` — a separate Angular project (not part of the .NET
solution), the UI for chatting with documents, managing uploads, and watching the backend
(live logs, health).

## Stack

- **Angular 22.3**, standalone components only, **zoneless** change detection
  (`provideZonelessChangeDetection()` stated explicitly in `app.config.ts`; there is no
  `zone.js`), `ChangeDetectionStrategy.OnPush` on every component.
- **Signals for all state**: small `signal`/`computed` stores (`core/session-store.ts`,
  `chat/chat-store.ts`, `documents/documents-store.ts`, `logs/log-stream.ts`);
  `httpResource` for read-only views (health, ingestion stats); **signal forms**
  (`form()` + `[formField]`, with `required`/`maxLength`) for the message box and the
  conversation rename box; `input()`/`output()`/`model()`/`viewChild()` for component APIs;
  `debounced()` for the log filter; `afterRenderEffect` for scroll-follow.
- Built-in control flow (`@if`/`@for`/`@switch`), lazy-loaded route
  components (`loadComponent`), `withComponentInputBinding()` so `:sessionId` arrives as an
  input, a `canMatch` guard that sends non-numeric `/chat/:id` to the not-found page.
- **Plain SCSS** with CSS custom properties for light and dark themes — no Tailwind, no
  Angular Material. Answers are set in a system serif (Charter/Iowan Old Style), the UI in
  the system sans, logs and code in the system monospace; no font downloads.
- **No third-party runtime packages** beyond Angular, RxJS and tslib. Small in-house
  pieces instead:
  - `shared/markdown.ts` — Markdown → HTML (headings, emphasis, inline and fenced code,
    block quotes, nested lists, GFM tables with alignment, rules, links). All text is
    HTML-escaped before any tag is produced; links allow only `http(s):`, `mailto:`, `/`
    and `#`; NUL characters are stripped so the renderer's internal placeholders can't be
    forged. Angular's sanitizer still runs on the `[innerHTML]` binding, so the renderer
    uses classes and elements (not `style`/`data-*`, which the sanitizer strips). No
    syntax colouring.
  - `shared/icon.ts` — inline SVG paths.
  - `shared/brand-mark.ts` (sidebar) and `chat/welcome-art.ts` (new-chat screen) — the
    artwork from the README banner (`docs/assets/banner.svg`), inlined so it follows the
    app's theme variables; `public/favicon.svg` is the mark as a favicon.
  - `core/toast.ts` + `shared/toast-outlet.ts` — toasts.
  - `shared/confirm-dialog.ts` — confirmations on the native `<dialog>` element.
- `HttpClient` uses the XHR backend (`withXhr()`), because only XHR reports upload
  progress; chat replies are a streamed POST and are read with `fetch`
  (`core/chat-stream.ts`).
- Formatting: Prettier (`.prettierrc`). No linter is configured.

## Scripts

| Script | Command | Purpose |
|---|---|---|
| `npm start` | `ng serve` | Dev server on `:5173` with the `/api` proxy (`proxy.conf.json`) |
| `npm run build` | `ng build` | Production build to `dist/` (type-checks templates with `strictTemplates`) |

Initial load is about 105 kB transferred (Angular itself is most of it); each page is a
lazy chunk of 1–8 kB transferred.

## Routes (`src/app/app.routes.ts`)

| Route | Component | Purpose |
|---|---|---|
| `/` | `ChatPage` | New chat — the first question creates the conversation |
| `/chat/:sessionId` | `ChatPage` | A conversation (digits only, via `canMatch`) |
| `/documents` | `DocumentsPage` | Upload, list, retry and delete documents |
| `/logs` | `LogsPage` | Live backend log console |
| `/health` | `HealthPage` | Database and model status |
| anything else | `NotFoundPage` | The bad path and a link to a new chat |

## Layout

```mermaid
flowchart TD
    App["App (app.ts)<br/>layout grid, mobile drawer, toasts"] --> Sidebar["Sidebar<br/>New chat, conversations, Documents / Logs / Health, theme"]
    App --> Outlet["router-outlet → current page"]
    Sidebar -->|SessionStore, root-provided| Outlet
```

`SessionStore` (root-provided) holds the conversation list, so renaming or deleting in the
sidebar shows up on every page. After a reply finishes, a conversation still titled
`New Conversation…` gets a generated title (`POST /sessions/{id}/title`) and the list
refreshes. Deleting the open conversation navigates to `/`. The "Document Rag" title at the
top of the sidebar is a link to `/` (the new-chat home page).

Scroll containers (`.thread` on the chat page, `.page` elsewhere) are `position: relative`, so
absolutely positioned `.sr-only` text inside them stays inside the scroller; otherwise it is
placed against the page and stretches it, making the outer frame scroll into blank space.

Below 52rem the sidebar becomes a drawer: hidden with `visibility: hidden` when closed (so
Tab and screen readers skip it), focus moves into it when it opens and back to the menu
button when it closes, Escape closes it.

## Talking to the backend

- `proxy.conf.json` proxies `/api/*` to `http://localhost:5240`, stripping the prefix.
- `core/session-api.ts` and `core/document-api.ts` wrap `HttpClient` and return promises
  (`firstValueFrom`); `core/api-error.ts` turns any error into a readable message (the
  API's `{ error }` body, plain text, or "the server is unreachable" for status 0).
- `core/chat-stream.ts` posts the question with `fetch` (`EventSource` can only GET) and
  reads the `text/event-stream` body through a `TextDecoderStream`. `parseChatEvents`
  (`core/chat-events.ts`) splits on blank lines, keeps the unfinished tail for the next
  read, reads only the `data:` lines of each frame, and skips malformed frames. A stream
  that ends without a `done` event is treated as a failure (the server saves a turn only
  when it sends `done`), and the reader is always released.
- `logs/log-stream.ts` uses `EventSource` on `GET /api/logs/stream`.
- See [03-api-reference.md](03-api-reference.md) for the event shapes.

## Chat (`chat/chat-store.ts`)

- **Messages are kept per conversation** (`Map<sessionId, Message[]>`), so a reply keeps
  streaming into its own conversation while another one is open, and coming back shows it
  intact. A conversation whose reply is streaming is not reloaded; every other load carries
  a token, so an older response can't overwrite a newer one.
- **One reply at a time.** While a reply is being written, the other conversations show
  "Another conversation is still getting its reply." and can't send. Stop and scan
  progress always belong to that one reply.
- On send, the question and an empty reply placeholder are added with negative local ids.
  Tokens and the final `done` event update the placeholder **by its id**. `done` swaps in
  the real message id, citations and token counts.
- An empty reply shows a typing indicator; `getFinalAnswerContent` substitutes the
  no-context text (mirroring `PromptBuilder.NoContextAnswer`) or "The model returned an
  empty response." so it never stays empty.
- Failure removes the two local messages, shows a toast and a "Send again" banner. Stop
  aborts the fetch (the backend treats it as a disconnect) and says the question wasn't
  saved.
- From the new-chat page, the first question creates the conversation, then sends. If the
  reader navigates away meanwhile, nothing pulls them back; if creation fails, the typed
  text is put back in the message box.
- The thread follows new text while the reader is at the bottom; scrolling up shows a
  "Latest" button.

### Search / Scan all

The message box has two toggle buttons (`aria-pressed`): **Search** (default) and
**Scan all**, with a hint that scan is for "how many" / "list all" questions. During a
scan the backend sends `progress` events; the page shows "Checked 12 of 30 documents" with
a progress bar, and the send button becomes Stop.

### Sources

Each answer ends with source cards: file name, a relevance bar and percentage. A citation
whose document was deleted shows the name struck through with "deleted". Total tokens
(search + prompt + completion) are shown under the answer.

## Documents (`documents/documents-store.ts`)

- The drop zone is a `<label>` around a real `<input type="file" multiple>`, so it works
  by keyboard; drag-and-drop is handled on the label. Files are checked client-side (PDF,
  DOCX, TXT, Markdown, up to 15 MB) before upload, matching the API's own checks.
- Each upload shows its own progress bar (XHR upload progress), then the list reloads.
- The list pages through `/documents` ("Show more documents"). While anything is
  `Pending` or `Processing`, an `effect` polls every 2 s (cleaned up when nothing is in
  flight or the page closes). Every list request carries a generation number, so a slower,
  older response never overwrites a newer one, and a poll tick is skipped while a reload is
  still running.
- Statuses read Queued / Indexing / Ready / Failed. Failed documents show their error and
  a retry button (`POST /documents/{id}/retry`). Delete asks for confirmation.
- Indexed and failed counts come from `GET /documents/stats` via `httpResource`, reloaded
  after each list change.

## Logs (`logs/log-stream.ts`, `logs/logs-page.*`, `logs/log-row.*`)

- Shows the server's in-memory log (the newest 1000 entries, replayed when the page opens)
  and then new entries live, **newest first**.
- **Application | System | All** preset (default **Application**) splits entries by their
  server-assigned `group`: System is health checks, `/documents/stats`, the log stream, the
  Documents page's background poll (sent with `X-Poll: true`) and framework logs. Level
  counts, the filter picker and the footer count follow the selected group; the other filters
  apply on top.
- The source column shows the short class name, or for request lines the endpoint route
  (`GET /documents/{id:long}`), which is their category; clicking it filters to that source. Older entries, and anything from before an API
  restart, are in the console and the log files.
- **Parsed lines.** Each row shows time, a three-letter level, the source (short class name)
  and the message built from the entry's `segments`: property values are tinted and
  clickable. Expanding a row lists the time, level, source and every property, each with
  "=" / "≠" buttons, plus the full stack trace.
- **A colour per level**: Verbose, Debug, Information, Warning, Error and Fatal each have
  their own colour (`--lvl-*` in `logs-page.scss`); warnings and worse also get a coloured
  left edge, errors and fatals a tinted row.
- **Client-side filters** (`logs/log-filters.ts`), all combined:
  - a toggle per level, with counts;
  - a debounced text search over the message, source, property values and exception;
  - value filters shown as chips — `key = value` or `key ≠ value` (click the operator to
    flip it), added by clicking a value in a line, the "=" / "≠" buttons in an expanded row,
    or the "Add filter" picker (field, then one of the values seen for it, most common
    first). `SessionId` chips show the conversation's name when known.
- While you're scrolled down reading, new entries arriving on top don't move what you're
  looking at (browser scroll anchoring, with a script fallback where it's missing); a
  "Latest" button scrolls back to the top.
- `EventSource` reconnects by itself after a network drop and sends `Last-Event-ID`; the
  server resumes exactly after it. When the browser gives up for good (an error response,
  such as the dev proxy's 502 while the API restarts), the page reconnects itself with
  backoff (1 s doubling to 15 s) and passes `?since=<last sequence>`. The server's named
  `ready`/`heartbeat` events open the connection and keep it alive; `onmessage` never sees them.
- Status: Live / Connecting / "Server unreachable, retrying…" / Paused (with a count of
  entries that arrived while paused). Pause/resume, clear, and download what's shown as a
  `.log` file (oldest first). At most 3000 entries are kept (and held while paused).
- Rows are keyed by a client-side id, so they stay unique across an API restart.

## Health

`httpResource` loads `GET /health`; "Check again" calls `reload()`. Each check shows what
the service is for, the model or database name, and Running/Down, under an overall
summary.

## Theming

`core/theme.ts` holds `system | light | dark` (persisted under `document-rag-theme` in
`localStorage`) and sets `data-theme` on `<html>`; the tokens in `styles.scss` switch on it.
An inline script in `index.html` applies the saved theme before first paint, so there's no
flash. The sidebar button cycles System → Light → Dark.

## Testing

The Angular app has no automated tests yet; `ng build` (with `strictTemplates`) is the
check. See [09-testing.md](09-testing.md).
