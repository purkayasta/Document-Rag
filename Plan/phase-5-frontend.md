# Phase 5 — Frontend (React 19.2 + Vite + React Compiler)

## Goal
A clean chat interface with a session sidebar (ChatGPT-like), a document upload panel, and real-time streaming of assistant responses.

---

## Sub-phases

Set up the toolchain first, then the data layer, then the shell, then feature areas, then the proxy that ties it to the backend.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **5.1 Project setup & theming** | Vite + Tailwind v4 + shadcn + light/dark theming | Phase 1–4 backend running |
| **5.2 Services** | `http.ts` + document/session/message services | 5.1 |
| **5.3 Routing & app shell** | `routes.tsx`, `main.tsx`, responsive `RootLayout` | 5.1, 5.2 |
| **5.4 Session sidebar** | session list/item, rename, delete, new chat | 5.2, 5.3 |
| **5.5 Chat area** | message list/bubble/input + SSE streaming | 5.2, 5.3 |
| **5.6 Document panel** | list, upload (progress), delete | 5.2, 5.3 |
| **5.7 Vite proxy** | `/api` → backend | 5.1 |

The reference sections below (Layout, Component Tree, Project Structure, Routing model, Frontend Principles) describe the whole app and apply across all sub-phases.

---

## Layout

```
┌──────────────────────────────────────────────────────────┐
│  [Document-Rag]                                  [☀ / 🌙]  │
├─────────────────────┬────────────────────────────────────┤
│  Sidebar            │  Chat Area                         │
│                     │                                    │
│  [+ New Chat]       │  ┌──────────────────────────────┐  │
│                     │  │  Messages                    │  │
│  Sessions:          │  │  (scrollable)                │  │
│  ─────────          │  │                              │  │
│  > Q3 Revenue...    │  │  user: What is the Q3...     │  │
│    Guide Summary    │  │  assistant: The revenue...   │  │
│    Product Specs    │  │                              │  │
│                     │  └──────────────────────────────┘  │
│  ─────────          │                                    │
│  [Documents]        │  [────────────────────] [Send]     │
│  ─────────          │                                    │
│  report.pdf    [x]  │                                    │
│  guide.md      [x]  │                                    │
│  [Upload file...]   │                                    │
└─────────────────────┴────────────────────────────────────┘
```

---

## Component Tree

```
App  (ThemeProvider)
├── Header
│   └── ModeToggle ............. shadcn DropdownMenu + Button (lucide Sun/Moon)
├── Sidebar
│   ├── NewChatButton ......... shadcn Button
│   ├── SessionList ........... shadcn ScrollArea
│   │   └── SessionItem (× N) . shadcn DropdownMenu (rename/delete) + AlertDialog (confirm delete)
│   ├── Separator ............. shadcn Separator
│   └── DocumentPanel
│       ├── DocumentList ...... shadcn ScrollArea
│       │   └── DocumentItem .. filename + shadcn Badge (tags) + Button (delete)
│       └── DocumentUpload .... shadcn Card dropzone + Progress (upload %)
└── ChatArea
    ├── MessageList ........... shadcn ScrollArea
    │   └── MessageBubble (× N) shadcn Card; assistant body via ReactMarkdown
    └── MessageInput
        ├── Textarea .......... shadcn Textarea (auto-resize)
        └── SendButton ........ shadcn Button
Toaster (Sonner) .............. global error toasts (mounted at root)
```

---

## Project Structure

Pages own routing and data orchestration; components are reusable and presentational. A component never reaches into the router or global state directly — everything it needs arrives via props/callbacks, so any component can be dropped anywhere.

```
src/
├── main.tsx                  ← ThemeProvider + RouterProvider + <Toaster/>
├── routes.tsx                ← createBrowserRouter route table
├── pages/                    ← route targets (own data fetching + orchestration)
│   └── ChatPage.tsx          ← "/" and "/chat/:sessionId"
├── layouts/
│   └── RootLayout.tsx        ← persistent shell: Sidebar + <Outlet/> (responsive)
├── components/               ← reusable, standalone, presentational
│   ├── ui/                   ← shadcn primitives (generated — do not hand-edit)
│   ├── theme-provider.tsx
│   ├── mode-toggle.tsx
│   ├── Sidebar.tsx
│   ├── SessionList.tsx · SessionItem.tsx
│   ├── DocumentPanel.tsx · DocumentList.tsx · DocumentItem.tsx · DocumentUpload.tsx
│   └── MessageList.tsx · MessageBubble.tsx · MessageInput.tsx
├── hooks/                    ← reusable logic (useSessions, useDocuments, useStreamingMessage) — call services
├── services/                 ← one module per resource (5.2)
│   ├── http.ts               ← shared fetch wrapper
│   ├── documentService.ts
│   ├── sessionService.ts
│   └── messageService.ts
└── lib/
    └── utils.ts              ← cn() (from shadcn init)
```

**Component contract:** each component takes data + event callbacks as props (e.g. `SessionItem` gets `session`, `isActive`, `onSelect`, `onRename`, `onDelete`) and holds only local UI state (e.g. "is renaming"). Pages and hooks own server state and navigation. This keeps every component standalone and unit-testable in isolation.

---

## Routing model (React Router v7, Data Mode)

- `RootLayout` renders the persistent `Sidebar` plus `<Outlet/>`; the sidebar survives navigation.
- `ChatPage` reads `useParams().sessionId` — present → load that session's messages; absent → empty state.
- "New Chat" and selecting a session call `useNavigate()` to `/chat/:id`. **The URL is the source of truth** for the active conversation: shareable, refresh-safe, and back/forward works.

The route table and entry point are built in sub-phase 5.3.

---

## Frontend Principles (apply to every sub-phase below)

1. **Responsive-first.** Build the mobile layout first, then enhance with Tailwind breakpoints (`sm: md: lg:`). On `< md` the sidebar collapses into a shadcn `Sheet` (drawer) opened by a header hamburger `Button`; on `≥ md` it's a fixed left column. The chat area is fluid width. Never assume a desktop viewport.
2. **No manual CSS.** The only stylesheet is `src/index.css` (the Tailwind import + shadcn-generated theme tokens). No `.module.css`, no styled-components, no inline `style={{…}}` with literal colors/sizes — only Tailwind utility classes + shadcn components + theme tokens. If something feels like it needs custom CSS, it almost always maps to existing Tailwind utilities.
3. **Standalone components.** A component must work anywhere it's imported — props in, callbacks out, no hidden dependency on a specific parent or route.
4. **Tokens, not colors.** (From Theming, reinforced here.) Token classes are what keep light/dark and responsive layouts free.
5. **Performance is the priority, over polish.** No dependency is added unless it earns its weight against actual cost (bundle size, re-render cost). Concretely:
   - **No list virtualization library.** This is a local, single-user tool — a conversation realistically runs tens to a few hundred messages, not thousands. React has no built-in virtualization (its reconciler still mounts a DOM node per rendered item; `useDeferredValue`/`useTransition` affect render *scheduling*, not node count), and a plain `.map()` over `MessageList`/`SessionList`/`DocumentList` inside a shadcn `ScrollArea` is cheap enough at this scale. Revisit only if real usage shows a session growing large enough to matter — don't pay the complexity/dependency cost up front for a scenario this app isn't expected to hit.
   - **Minimize re-renders during streaming.** Token-by-token SSE updates must not re-render the whole message list on every token — only the single streaming bubble updates. `MessageBubble` is wrapped in `React.memo`.
   - **No unused dependencies.** Every library added in 5.1.2 is used by a concrete requirement in this plan — no state-management library, no CSS-in-JS, no animation library, no icon set beyond `lucide-react` (bundled with shadcn).

---

## Sub-phase 5.1 — Project setup & theming

> **Delivers:** the Vite project, Tailwind v4, shadcn/ui + components, and light/dark theming. · **Depends on:** the backend running. · **Checkpoint:** the app boots with a styled shadcn component and a working light/dark toggle.

### 5.1.1 — Vite project + Tailwind v4 + path aliases

Run from the repo root:
```
npm create vite@latest src/Frontend/document-rag-ui -- --template react-ts
cd src/Frontend/document-rag-ui
npm install
```

```
npm install tailwindcss @tailwindcss/vite
npm install -D @types/node babel-plugin-react-compiler
```

> `create-vite`'s `react-ts` template ships React 19.2 (latest stable, June 2026) — no version pin needed. The **React Compiler** reached stable 1.0 (Oct 2025); it auto-memoizes components, so **no manual `useMemo`/`useCallback`/`React.memo`** unless the compiler bails out on a specific component. The one exception in this plan is the streaming functional update in 5.5.1 (`onToken`) — that's about object identity, which the compiler doesn't change.

`src/index.css` — replace contents with the Tailwind v4 entry (shadcn `init` injects its theme tokens here):
```css
@import "tailwindcss";
```

`tsconfig.json` **and** `tsconfig.app.json` — add the path alias so `@/` resolves to `src/`:
```json
"compilerOptions": {
  "baseUrl": ".",
  "paths": { "@/*": ["./src/*"] }
}
```

`vite.config.ts` — add the Tailwind plugin and the `@` alias (this file also holds the API proxy from 5.7):
```typescript
import path from "path";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import tailwindcss from "@tailwindcss/vite";

export default defineConfig({
  plugins: [
    react({ babel: { plugins: ["babel-plugin-react-compiler"] } }),
    tailwindcss(),
  ],
  resolve: { alias: { "@": path.resolve(__dirname, "./src") } },
  server: { /* proxy — see 5.7 */ },
});
```

### 5.1.2 — Initialize shadcn/ui

```
npx shadcn@latest init
```

At the prompt choose **base color: Neutral** and keep **CSS variables: yes** (`tailwind.cssVariables: true` in `components.json`). This writes the theme tokens into `src/index.css`, adds the `cn()` helper at `src/lib/utils.ts`, and creates `components.json`. Base color is a one-line change later, so Neutral is just a sensible default.

Add the components this UI uses:
```
npx shadcn@latest add button input textarea card scroll-area dialog alert-dialog \
    dropdown-menu separator sheet skeleton progress badge sonner tooltip
```

(`sheet` is the mobile sidebar drawer — see Frontend Principles.)

**Other dependencies**
- `react-router` — routing (v7, Data Mode): `npm install react-router`
- `react-markdown` — render assistant markdown responses (inside shadcn-styled containers)
- `react-dropzone` — drag-and-drop upload (wraps a shadcn `Card` dropzone)
- `lucide-react` — icon set (installed by shadcn `init`); trash / send / plus / sun-moon / menu icons
- No state-management library — React `useState` + `useReducer` + small hooks are sufficient at this scale

### 5.1.3 — Theming (shadcn CSS variables + light/dark)

All colors come from shadcn's semantic CSS-variable tokens (`background`, `foreground`, `primary`, `muted`, `border`, `destructive`, …) defined once in `src/index.css`. Components reference these tokens, so the whole app re-themes from one place.

**Rule:** never hard-code hex values in components — use the Tailwind token classes (`bg-background`, `text-foreground`, `bg-primary`, `text-muted-foreground`, `border-border`, `text-destructive`, …). This is what makes light/dark and any future palette swap free.

**Dark mode** follows shadcn's Vite guide — a `.dark` class on `<html>` overrides the same tokens:
- `src/components/theme-provider.tsx` — `useState` + `localStorage`, applies the `dark`/`light` class to `document.documentElement` (light / dark / system)
- `src/components/mode-toggle.tsx` — a `DropdownMenu` + `Button` with Sun/Moon icons
- wrap `<App/>` in `<ThemeProvider defaultTheme="system" storageKey="document-rag-theme">`
- mount one `<Toaster />` (Sonner) at the root for error toasts

---

## Sub-phase 5.2 — Services

> **Delivers:** one typed module per resource over a shared fetch wrapper. · **Depends on:** 5.1. · **Checkpoint:** each service's functions call the proxied backend and return typed results. **Components never call `fetch` directly — they go through a hook, which calls a service.**

### 5.2.1 — Services layer

One service per resource in `src/services/` — `documentService`, `sessionService`, `messageService`. A shared `http.ts` holds the base fetch wrapper (path prefix, JSON parse, error → thrown `Error`) so services don't repeat boilerplate. Each service is a standalone module importable anywhere.

`src/services/http.ts`
```typescript
const BASE = "/api";   // Vite proxy strips /api → backend (5.7)

export async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${BASE}${path}`, init);
  if (!res.ok) throw new Error((await res.text()) || res.statusText);
  return res.status === 204 ? (undefined as T) : res.json();
}

const json = (body: unknown): RequestInit => ({
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify(body),
});
export { json };
```

`src/services/documentService.ts`
```typescript
export const documentService = {
  list:   (): Promise<DocumentDto[]> => http("/documents"),
  remove: (id: string): Promise<void> => http(`/documents/${id}`, { method: "DELETE" }),

  // Upload uses XHR (not fetch) — fetch cannot report upload progress for the Progress bar.
  upload: (file: File, onProgress?: (pct: number) => void): Promise<DocumentDto> =>
    new Promise((resolve, reject) => {
      const form = new FormData();
      form.append("file", file);
      const xhr = new XMLHttpRequest();
      xhr.open("POST", "/api/documents");
      xhr.upload.onprogress = (e) =>
        e.lengthComputable && onProgress?.(Math.round((e.loaded / e.total) * 100));
      xhr.onload = () =>
        xhr.status >= 200 && xhr.status < 300
          ? resolve(JSON.parse(xhr.responseText))
          : reject(new Error(xhr.responseText || xhr.statusText));
      xhr.onerror = () => reject(new Error("Upload failed"));
      xhr.send(form);
    }),
};
```

`src/services/sessionService.ts`
```typescript
export const sessionService = {
  list:   (): Promise<SessionDto[]> => http("/sessions"),
  create: (): Promise<SessionDto> => http("/sessions", { method: "POST" }),
  get:    (id: string): Promise<SessionWithMessages> => http(`/sessions/${id}`),
  rename: (id: string, title: string): Promise<SessionDto> =>
            http(`/sessions/${id}`, { method: "PATCH", ...json({ title }) }),
  remove: (id: string): Promise<void> => http(`/sessions/${id}`, { method: "DELETE" }),
};
```

`src/services/messageService.ts`
```typescript
export const messageService = {
  list: (sessionId: string): Promise<MessageDto[]> => http(`/sessions/${sessionId}/messages`),

  // Streaming send — raw fetch + ReadableStream (SSE). Implementation in 5.5.2.
  send: (
    sessionId: string,
    content: string,
    onToken: (token: string) => void,
    onDone: (messageId: string) => void,
  ): Promise<void> => { /* see 5.5.2 */ },
};
```

For streaming use `fetch` + `ReadableStream`. Do NOT use `EventSource` (no POST / custom headers).

---

## Sub-phase 5.3 — Routing & app shell

> **Delivers:** the route table, entry point, and responsive `RootLayout`. · **Depends on:** 5.1, 5.2. · **Checkpoint:** navigating to `/chat/:id` loads a conversation; the sidebar persists; on mobile it's a `Sheet`.

### 5.3.1 — Routes & entry point

`routes.tsx`:
```tsx
import { createBrowserRouter } from "react-router";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <RootLayout />,                         // Sidebar + <Outlet/>
    children: [
      { index: true, element: <ChatPage /> },        // empty state
      { path: "chat/:sessionId", element: <ChatPage /> },
    ],
  },
]);
```

`main.tsx`:
```tsx
import { RouterProvider } from "react-router/dom";

createRoot(document.getElementById("root")!).render(
  <ThemeProvider defaultTheme="system" storageKey="document-rag-theme">
    <RouterProvider router={router} />
    <Toaster />
  </ThemeProvider>
);
```

### 5.3.2 — Responsive app shell (RootLayout)

Build `RootLayout`:
- `≥ md`: fixed-width left `Sidebar` column + fluid `<Outlet/>` chat area (`flex` / `grid` with `md:` breakpoint).
- `< md`: header shows a hamburger `Button` that opens the `Sidebar` inside a shadcn `Sheet`; chat area takes the full width. Selecting a session closes the `Sheet`.
- Header holds the app title (links to `/`), the mobile hamburger, and the `ModeToggle`.

`Sidebar` is one component reused in both the desktop column and the mobile `Sheet` body — same props, no duplication.

---

## Sub-phase 5.4 — Session sidebar

> **Delivers:** the session list with new/rename/delete. · **Depends on:** 5.2, 5.3. · **Checkpoint:** sessions load, new chat creates + navigates, rename and delete work with confirm.

- Loads sessions on mount via `GET /sessions`
- Shows session title + truncated last message preview; list wrapped in a shadcn `ScrollArea`
- Clicking a session loads it into the chat area
- "New Chat" `Button` calls `POST /sessions` and switches to the new empty session
- Per-item actions via a shadcn `DropdownMenu` (⋯): **Rename** → inline `Input` → `PATCH /sessions/{id}` on blur/Enter; **Delete** → shadcn `AlertDialog` confirm → `DELETE /sessions/{id}`
- Active session highlighted with token classes (`bg-muted` / `text-foreground`), not hard-coded colors

---

## Sub-phase 5.5 — Chat area

> **Delivers:** the message view, input, and token-by-token streaming. · **Depends on:** 5.2, 5.3. · **Checkpoint:** sending a message streams the answer into a bubble in real-time.

### 5.5.1 — Chat area

- When a session is selected, load messages via `GET /sessions/{id}`
- Message list is a plain `.map()` over messages inside a shadcn `ScrollArea` — no virtualization (see Frontend Principles above for why: this app's realistic conversation length doesn't need it)
- Each `MessageBubble` is a shadcn `Card`, wrapped in `React.memo` — user vs assistant differentiated by token classes (`bg-primary text-primary-foreground` vs `bg-muted text-foreground`)
- Assistant messages rendered with `ReactMarkdown` (handles code blocks, lists, etc.) inside the card
- Auto-scroll to bottom on new message (`scrollIntoView` on a bottom sentinel element)
- Input: shadcn `Textarea` that auto-resizes; submit on Enter (Shift+Enter for newline)
- While assistant is responding: stream tokens in real-time into the active bubble **only** — update state so just the last message's content changes (functional `setState`, not a full list replacement), so `React.memo` skips re-rendering every prior bubble on every token
- Send `Button` disabled while streaming

### 5.5.2 — SSE streaming implementation

This is the body of `messageService.send` (5.2):

```typescript
async function sendMessage(sessionId, content, onToken, onDone) {
  const response = await fetch(`/api/sessions/${sessionId}/messages`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ content }),
  });

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = '';

  while (true) {
    const { done, value } = await reader.read();
    if (done) break;

    buffer += decoder.decode(value, { stream: true });
    const lines = buffer.split('\n\n');
    buffer = lines.pop() ?? '';

    for (const line of lines) {
      if (line.startsWith('data: ')) {
        const event = JSON.parse(line.slice(6));
        if (event.type === 'token') onToken(event.content);
        if (event.type === 'done') onDone(event.messageId);
      }
    }
  }
}
```

`onToken` in the consuming component (5.5.1) must append to only the last message's content via a functional update (`setMessages(prev => [...prev.slice(0, -1), { ...prev.at(-1), content: prev.at(-1).content + token }])`), not rebuild the array from scratch with new object identities for every message — otherwise the untouched bubbles above it get fresh props and re-render on every token. (The React Compiler auto-memoizes `MessageBubble`, so no manual `React.memo` — but that only skips re-renders when the props keep the same identity, which is exactly what the functional update preserves.)

---

## Sub-phase 5.6 — Document panel

> **Delivers:** the document list, drag-drop upload with progress, and delete. · **Depends on:** 5.2, 5.3. · **Checkpoint:** uploading shows a progress bar and the file appears; delete removes it.

Located in the sidebar below sessions.

- List of uploaded documents: filename, tag `Badge`s, and a delete `Button` (trash icon)
- Drag-and-drop zone is a shadcn `Card` (react-dropzone), with click-to-browse fallback
- Per-file shadcn `Progress` bar during upload
- On upload complete: file appears in list
- Upload error: Sonner `toast` (not inline) — `toast.error(...)`
- Supported types shown as hint: "PDF, DOCX, TXT, MD"

---

## Sub-phase 5.7 — Vite proxy

> **Delivers:** the `/api` → backend proxy that the services depend on. · **Depends on:** 5.1. · **Checkpoint:** a service call from the browser reaches the backend.

In `vite.config.ts`, proxy `/api/*` to the backend and rewrite to strip the `/api` prefix — backend routes start with `/sessions`, `/documents`, `/health`, not `/api/...`:
```typescript
server: {
  proxy: {
    '/api': {
      target: 'http://localhost:5000',
      rewrite: (path) => path.replace(/^\/api/, '')
    }
  }
}
```

---

## UX Details

- **Empty state**: when no session is selected, show centered "Select or start a new conversation" placeholder
- **Loading state**: shadcn `Skeleton` loaders while fetching sessions/messages
- **Document upload in progress**: disable send button and show "Indexing document..." status
- **Errors**: surface failed requests via Sonner `toast.error(...)` from the root `<Toaster />`
- **Theming**: every surface uses token classes so light/dark both look correct out of the box; `ModeToggle` in the header switches and persists the theme
